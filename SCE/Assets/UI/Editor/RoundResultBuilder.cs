using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 라운드 결과 화면 프리팹을 만든다 (Pixel/11_RoundResult 시안).
///   Assets/UI/Prefabs/Panel_RoundResult.prefab    — 도트 UI (640x360, Scale 3)
///   Assets/UI/Prefabs/UI_Panel_RoundResult.prefab — 캔버스 + UI_Panel_RoundResult + 위 패널 (다른 UI_Panel_* 와 같은 구조)
///   Addressables Prefabs_UI 그룹에 주소 UI_Panel_RoundResult, label PreLoad 로 등록
/// 프리팹이 없으면 에디터가 켜질 때(스크립트 컴파일 뒤) 한 번 자동으로 만든다. 다시 만들기: Tools > Soko UI > Panels > RoundResult
/// </summary>
[InitializeOnLoad]
public static class RoundResultBuilder
{
    const string SpriteRoot = "Assets/UI/Sprites";
    const string PrefabRoot = "Assets/UI/Prefabs";
    const string PanelPath = PrefabRoot + "/Panel_RoundResult.prefab";
    const string WrapperPath = PrefabRoot + "/UI_Panel_RoundResult.prefab";
    const string TemplateWrapperPath = PrefabRoot + "/UI_Panel_Clear.prefab"; // 캔버스 설정을 그대로 따른다
    const string Font12Path = "Assets/UI/Fonts/Galmuri11 Pixel.asset";
    const string Font15Path = "Assets/UI/Fonts/Galmuri14 Pixel.asset";
    const string Address = "UI_Panel_RoundResult";
    const string GroupName = "Prefabs_UI";
    const string Label = "PreLoad";
    const string CaptureDir = "Temp/Captures";
    const string CaptureRequest = CaptureDir + "/RoundResult.request";

    static readonly Vector2 Screen = new Vector2(640, 360);
    static readonly Vector2 TL = new Vector2(0, 1), TC = new Vector2(0.5f, 1), C = new Vector2(0.5f, 0.5f);
    static readonly Vector2 ML = new Vector2(0, 0.5f), MR = new Vector2(1, 0.5f), BC = new Vector2(0.5f, 0);

    static readonly Color White = Hex("FFFFFF"), Grey = Hex("B4B8C4"), Shadow = Hex("0E122A");
    static readonly Color DimColor = Hex("080A18"), BarFrame = Hex("464C68"), BarBg = Hex("0E122A");
    static readonly Color BarPrev = Hex("D6BD00"), BarPrevShade = Hex("AF8600"), BarNew = Hex("FEF56B"), BarNewShade = Hex("EAD932");

    // 시안 배치 (640x360, 왼쪽 위 원점)
    const float Y_ROUND = 92, Y_GOT = 124;       // 1층
    const float BAR_TOP = 163, BAR_W = 240, BAR_H = 12, Y_UNDER = 187; // 2층
    const float Y_LEFT = 229;                    // 3층
    const int DimAlpha = 170;

    static RoundResultBuilder()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            if (File.Exists(WrapperPath) == false)
                Build();
            if (File.Exists(CaptureRequest)) // 확인용 캡처 요청 (Temp 폴더, 커밋되지 않음)
            {
                File.Delete(CaptureRequest);
                Capture();
            }
        };
    }

    [MenuItem("Tools/Soko UI/Panels/RoundResult")]
    public static void Build()
    {
        var font12 = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Font12Path);
        var font15 = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Font15Path);
        var template = AssetDatabase.LoadAssetAtPath<GameObject>(TemplateWrapperPath);
        if (font12 == null || font15 == null || template == null || LoadSprite("RoundResult/text_TIME_UP.png") == null)
        {
            Debug.LogError("[RoundResult] 폰트 / UI_Panel_Clear / text_TIME_UP 을 찾지 못해 만들지 않았습니다.");
            return;
        }

        // 열려 있는 씬을 건드리지 않도록 미리보기 씬에서 만든다
        var scene = EditorSceneManager.NewPreviewScene();
        try { BuildIn(scene, font12, font15, template); }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    static void BuildIn(Scene scene, TMP_FontAsset font12, TMP_FontAsset font15, GameObject template)
    {
        // ── Panel_RoundResult ──
        var panel = Node(null, "Panel_RoundResult");
        SceneManager.MoveGameObjectToScene(panel.gameObject, scene);
        panel.anchorMin = panel.anchorMax = panel.pivot = C;
        panel.anchoredPosition = Vector2.zero;
        panel.sizeDelta = Screen;
        panel.localScale = new Vector3(3, 3, 1);

        // 화면 전체만 어둡게 (판·띠 없음). 뒤의 게임으로 클릭이 가지 않게 막는다
        var dim = Img(panel, "Img_Dim", null);
        dim.color = new Color(DimColor.r, DimColor.g, DimColor.b, DimAlpha / 255f);
        dim.raycastTarget = true;
        Place(dim.rectTransform, C, C, 320, 180, 960, 540, Screen);

        // TIME UP 은 코드가 켠다 (프리팹에서는 결과 배치가 잘 보이도록 꺼 둔다)
        ImgAt(panel, "Img_TimeUp", "RoundResult/text_TIME_UP.png", C, C, 320, 180).enabled = false;

        var group = Node(panel, "Group_Result");
        Stretch(group);
        var canvasGroup = group.gameObject.AddComponent<CanvasGroup>();
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;

        // 1층: ROUND n (VS 화면과 같은 자리) + 이번 라운드 점령
        ImgAt(group, "Img_Round", "StageStart/text_ROUND.png", C, ML, 258, Y_ROUND);
        ImgAt(group, "Img_RoundNum", "StageStart/text_round_num_2.png", C, ML, 365, Y_ROUND);
        var row = Row(group, "Row_Got", C, C, 320, Y_GOT, 23, TextAnchor.MiddleLeft);
        ImgAt(row, "Img_TileIcon", "Clear/icon_tile_flip.png", TL, TL, 0, 0);
        Space(row, 6);
        Digits(row, "Txt_Got", "digits_s3_yellow", "53");

        // 2층: 막대 (끝 = 목표). 테두리 1px 안에 지난 누적(진한 노랑) + 이번 라운드(밝은 노랑), 아래 1px 그늘
        var frame = Img(group, "Img_BarFrame", null);
        frame.color = BarFrame;
        Place(frame.rectTransform, C, TC, 320, BAR_TOP, BAR_W, BAR_H, Screen);
        var bg = Img(frame.transform, "Img_BarBg", null);
        bg.color = BarBg;
        Stretch(bg.rectTransform);
        bg.rectTransform.offsetMin = new Vector2(1, 1);
        bg.rectTransform.offsetMax = new Vector2(-1, -1);
        float inner = BAR_W - 2;
        int pa = Mathf.RoundToInt(inner * 62 / 240f), pb = Mathf.RoundToInt(inner * 115 / 240f); // 시안 값 (코드가 덮어쓴다)
        BarFill(frame.transform, "Img_BarPrev", BarPrev, BarPrevShade, 1, pa);
        BarFill(frame.transform, "Img_BarNew", BarNew, BarNewShade, 1 + pa, pb - pa);

        // 막대 아래 양 끝: "누적" / "⚑ 115/240" (같은 크기 12px)
        float left = 320 - BAR_W / 2, right = 320 + BAR_W / 2;
        Txt(group, "Txt_TotalLabel", "누적", font12, 12, Grey, TextAlignmentOptions.Left, C, ML, left, Y_UNDER, 40, 16);
        var flag = ImgAt(group, "Img_Flag", "StageStart/icon_flag.png", C, MR, right - 60, Y_UNDER);
        var total = Txt(group, "Txt_Total", "115", font12, 12, White, TextAlignmentOptions.Right, C, MR, right - 30, Y_UNDER, 24, 16);
        var goal = Txt(group, "Txt_Goal", "/240", font12, 12, Grey, TextAlignmentOptions.Right, C, MR, right, Y_UNDER, 30, 16);
        // 오른쪽 끝부터 채우기 (UI_Panel_RoundResult.LayoutTotalRow 와 같은 계산)
        total.ForceMeshUpdate(); goal.ForceMeshUpdate();
        float gw = Mathf.Ceil(goal.preferredWidth), tw = Mathf.Ceil(total.preferredWidth);
        goal.rectTransform.sizeDelta = new Vector2(gw, 16);
        total.rectTransform.sizeDelta = new Vector2(tw, 16);
        total.rectTransform.anchoredPosition = new Vector2(goal.rectTransform.anchoredPosition.x - gw, total.rectTransform.anchoredPosition.y);
        flag.rectTransform.anchoredPosition = new Vector2(goal.rectTransform.anchoredPosition.x - gw - tw - 4, flag.rectTransform.anchoredPosition.y);

        // 3층: 남은 목표 (한 단계 큰 15px)
        Txt(group, "Txt_Left", "남은 목표 125칸", font15, 15, White, TextAlignmentOptions.Center, C, C, 320, Y_LEFT, 200, 18);

        ImgAt(group, "Img_PressAnyKey", "Clear/text_PRESS_ANY_KEY.png", BC, C, 320, 338);

        LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
        foreach (var s in panel.GetComponentsInChildren<PixelTextShadow>(true))
            s.Sync();

        var panelAsset = PrefabUtility.SaveAsPrefabAsset(panel.gameObject, PanelPath);
        Object.DestroyImmediate(panel.gameObject);

        // ── UI_Panel_RoundResult (캔버스는 UI_Panel_Clear 와 같은 설정) ──
        var wrapper = new GameObject("UI_Panel_RoundResult", typeof(RectTransform));
        SceneManager.MoveGameObjectToScene(wrapper, scene);
        wrapper.layer = template.layer;
        foreach (var type in new[] { typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster) })
        {
            var src = template.GetComponent(type);
            var dst = wrapper.GetComponent(type);
            if (dst == null)
                dst = wrapper.AddComponent(type);
            if (src != null)
                EditorUtility.CopySerialized(src, dst);
        }
        var popup = wrapper.AddComponent<UI_Panel_RoundResult>();
        var so = new SerializedObject(popup);
        var nums = so.FindProperty("_roundNumSprites");
        nums.arraySize = 3;
        for (int i = 0; i < 3; i++)
            nums.GetArrayElementAtIndex(i).objectReferenceValue = LoadSprite("StageStart/text_round_num_" + (i + 1) + ".png");
        so.ApplyModifiedPropertiesWithoutUndo();

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(panelAsset, scene);
        instance.transform.SetParent(wrapper.transform, false);
        var irt = (RectTransform)instance.transform;
        irt.anchorMin = irt.anchorMax = irt.pivot = C;
        irt.anchoredPosition = Vector2.zero;
        irt.sizeDelta = Screen;
        irt.localScale = new Vector3(3, 3, 1);

        PrefabUtility.SaveAsPrefabAsset(wrapper, WrapperPath);
        Object.DestroyImmediate(wrapper);

        RegisterAddressable();
        Debug.Log("[RoundResult] Panel_RoundResult / UI_Panel_RoundResult 프리팹을 만들고 Addressables(" + GroupName + ", " + Address + ", " + Label + ")에 등록했습니다.");
    }

    /// <summary>1920x1080 으로 그려 Temp/Captures 에 저장 (TIME UP / 결과). 씬은 건드리지 않는다.</summary>
    [MenuItem("Tools/Soko UI/Capture/RoundResult")]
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
            cam.backgroundColor = Hex("5A7D4E"); // 게임 바닥 비슷한 색 (어둡게 덮이는지 보려고)
            cam.orthographic = true;
            cam.targetTexture = target;

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var canvas = inst.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 10;
            canvas.scaleFactor = 1; // 1920x1080 = 기준 해상도

            var group = inst.GetComponentInChildren<CanvasGroup>(true);
            var timeUp = inst.transform.Find("Panel_RoundResult/Img_TimeUp").GetComponent<Image>();

            group.alpha = 0; timeUp.enabled = true;
            RenderTo(cam, target, inst, CaptureDir + "/round_result_timeup.png");
            group.alpha = 1; timeUp.enabled = false;
            RenderTo(cam, target, inst, CaptureDir + "/round_result_final.png");
            Debug.Log("[RoundResult] 캡처 저장: " + CaptureDir);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(target);
        }
    }

    static void RenderTo(Camera cam, RenderTexture target, GameObject root, string path)
    {
        foreach (var layout in root.GetComponentsInChildren<LayoutGroup>(true))
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)layout.transform);
        foreach (var t in root.GetComponentsInChildren<TMP_Text>(true))
            t.ForceMeshUpdate(true, true);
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

    /// <summary>다른 UI_Panel_* 처럼 Prefabs_UI 그룹, 주소 = 이름, label PreLoad. 그룹·설정 파일만 저장한다.</summary>
    static void RegisterAddressable()
    {
        var settings = AddressableAssetSettingsDefaultObject.Settings;
        var group = settings != null ? settings.FindGroup(GroupName) : null;
        if (group == null)
        {
            Debug.LogError("[RoundResult] Addressables 그룹 " + GroupName + " 이 없어 등록하지 못했습니다.");
            return;
        }
        string guid = AssetDatabase.AssetPathToGUID(WrapperPath);
        var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, group, false, false);
        if (entry.address != Address)
            entry.SetAddress(Address, false);
        if (entry.labels.Contains(Label) == false)
            entry.SetLabel(Label, true, false, false);
        settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, false);
        AssetDatabase.SaveAssetIfDirty(group);
        AssetDatabase.SaveAssetIfDirty(settings);
    }

    #region 도우미 (SokoUIBuilder 와 같은 규칙)

    static RectTransform Node(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = LayerMask.NameToLayer("UI");
        if (parent != null)
            go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = C;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    // (x, y) = 시안 좌표 (부모 왼쪽 위 원점, +y 아래)에서 pivot 이 올 위치
    static void Place(RectTransform rt, Vector2 anchor, Vector2 pivot, float x, float y, float w, float h, Vector2 parentSize)
    {
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(x - anchor.x * parentSize.x, parentSize.y - y - anchor.y * parentSize.y);
    }

    static Sprite LoadSprite(string relPath)
    {
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteRoot + "/" + relPath);
        if (sprite == null)
            Debug.LogError("[RoundResult] Sprite not found: " + SpriteRoot + "/" + relPath);
        return sprite;
    }

    static Image Img(Transform parent, string name, string sprite)
    {
        var rt = Node(parent, name);
        rt.gameObject.AddComponent<CanvasRenderer>();
        var img = rt.gameObject.AddComponent<Image>();
        img.raycastTarget = false;
        if (sprite != null)
            img.sprite = LoadSprite(sprite);
        return img;
    }

    // 스프라이트 원래 크기 (Set Native Size)
    static Image ImgAt(Transform parent, string name, string sprite, Vector2 anchor, Vector2 pivot, float x, float y)
    {
        var img = Img(parent, name, sprite);
        var size = img.sprite != null ? img.sprite.rect.size : Vector2.zero;
        Place(img.rectTransform, anchor, pivot, x, y, size.x, size.y, Screen);
        return img;
    }

    static void BarFill(Transform frame, string name, Color color, Color shade, float x, float width)
    {
        var fill = Img(frame, name, null);
        fill.color = color;
        var rt = fill.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = ML;
        rt.anchoredPosition = new Vector2(x, 0);
        rt.sizeDelta = new Vector2(width, BAR_H - 2);
        var line = Img(rt, "Img_Shade", null);
        line.color = shade;
        var lrt = line.rectTransform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = new Vector2(1, 0);
        lrt.pivot = new Vector2(0.5f, 0);
        lrt.anchoredPosition = Vector2.zero;
        lrt.sizeDelta = new Vector2(0, 1);
    }

    // 가로 묶음. 내용 길이가 바뀌어도 pivot 쪽(가운데)이 고정된다
    static RectTransform Row(Transform parent, string name, Vector2 anchor, Vector2 pivot, float x, float y, float height, TextAnchor align)
    {
        var row = Node(parent, name);
        Place(row, anchor, pivot, x, y, 0, height, Screen);
        var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.childAlignment = align;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        layout.spacing = 0;
        var fitter = row.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        return row;
    }

    static void Space(Transform row, float width)
    {
        Node(row, "Space").sizeDelta = new Vector2(width, 1);
    }

    // 도트 숫자 (digits_s{배율}_{색}). 글자 간격 = 6 x 배율
    static PixelDigits Digits(Transform parent, string name, string sheet, string text)
    {
        var digits = Node(parent, name).gameObject.AddComponent<PixelDigits>();
        string[] order = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "s", "slash" };
        var sprites = AssetDatabase.LoadAllAssetsAtPath(SpriteRoot + "/Common/" + sheet + ".png").OfType<Sprite>().ToList();
        var glyphs = order.Select(o => sprites.FirstOrDefault(s => s.name == sheet + "_" + o)).ToArray();
        digits.SetGlyphs(glyphs, 6 * int.Parse(sheet.Substring("digits_s".Length, 1)));
        digits.Text = text;
        digits.Rebuild();
        return digits;
    }

    // 한글 글자 + 1px 그림자 (그림자는 바로 앞 형제 "<이름>_Shadow")
    static TextMeshProUGUI Txt(Transform parent, string name, string text, TMP_FontAsset font, float size, Color color,
        TextAlignmentOptions align, Vector2 anchor, Vector2 pivot, float x, float y, float w, float h)
    {
        var shadow = CreateText(parent, name + "_Shadow", text, font, size, Shadow, align);
        var main = CreateText(parent, name, text, font, size, color, align);
        Place(main.rectTransform, anchor, pivot, x, y, w, h, Screen);
        shadow.gameObject.AddComponent<PixelTextShadow>().Init(main, new Vector2(1, -1));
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
