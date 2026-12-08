using System;
using System.Collections.Generic;
using System.IO;
using Data;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Stage 목록과의 연결 — 스테이지 · 라운드 조건의 StageId를 Stage 목록(StageCatalog JSON)에서 고르고, 목록에 없는 StageId를 검사한다.
/// Stage 목록 파일은 읽기만 한다 (디스크에 저장된 내용 기준). 파일이 바뀌었을 때만 다시 읽고, 형식 검사는 게임과 같은 StageCatalog.TryParse를 쓴다.
/// </summary>
public sealed partial class InteractionEditorWindow
{
    /// <summary>Stage 목록 파일 이름 — 게임은 같은 파일을 Addressable로 읽는다. 이름으로 찾으므로 폴더를 옮겨도 따라간다.</summary>
    private const string StageCatalogFileName = "StageCatalog.json";

    private readonly List<StageInfoData> _stageInfos = new List<StageInfoData>();
    private readonly List<string> _stageCatalogErrors = new List<string>();
    private string _stageCatalogPath;        // 찾은 Stage 목록 파일 (프로젝트 기준 경로, 없으면 null)
    private string _stageCatalogReadPath;    // 마지막으로 읽은 파일
    private DateTime _stageCatalogWriteTime; // 마지막으로 읽은 파일의 수정 시각
    private bool _stageCatalogValid;         // 마지막으로 읽은 목록에 쓸 수 있는 Stage가 있는가

    #region 파라미터 패널의 전용 칸 (InteractionNodeInspector가 호출)
    /// <summary>전용 칸 — 상태와 이어진 칸, Stage와 이어진 칸 순서로 찾는다. 해당 없으면 null (패널이 기본 칸을 쓴다).</summary>
    private VisualElement BuildLinkedField(object node, SerializedProperty field)
    {
        return BuildStateLinkedField(node, field) ?? BuildStageLinkedField(node, field);
    }

    /// <summary>스테이지 · 라운드 조건의 StageId만 전용 칸으로 그린다. Stage 목록을 읽지 못했으면 null — 직접 입력하는 기본 칸으로 둔다.</summary>
    private VisualElement BuildStageLinkedField(object node, SerializedProperty field)
    {
        if (node is StageRoundCondition && field.name == nameof(StageRoundCondition.StageId) && EnsureStageCatalog())
            return BuildStageIdField(field);
        return null;
    }

    /// <summary>StageId — 직접 입력하지 않고 Stage 목록에서 고른다 (없는 Stage 방지). 아래에 그 Stage의 정보를 보여 준다.</summary>
    private VisualElement BuildStageIdField(SerializedProperty field)
    {
        string path = field.propertyPath;
        int current = field.intValue;
        StageInfoData info = FindStageInfo(current);

        var box = new VisualElement();
        box.style.marginTop = 2;
        box.style.marginBottom = 2;

        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;

        var label = new Label(ObjectNames.NicifyVariableName(field.name));
        label.style.minWidth = 60;
        row.Add(label);

        Button pick = null;
        pick = new Button(() => PickStageId(pick, path))
        {
            text = info != null ? $"{current} · {info.DisplayName}" : current.ToString(),
            tooltip = "눌러서 Stage 목록에서 고르기",
        };
        pick.style.flexGrow = 1;
        pick.style.minHeight = 18;
        pick.style.unityTextAlign = TextAnchor.MiddleLeft;
        row.Add(pick);
        box.Add(row);

        var status = new Label();
        status.style.paddingLeft = 4;
        status.style.whiteSpace = WhiteSpace.Normal;
        if (info != null)
        {
            status.text = $"맵 {info.MapDataKey}";
            status.style.opacity = 0.7f;
        }
        else
        {
            status.text = "Stage 목록에 없는 StageId — 이 조건은 항상 거짓입니다. 버튼을 눌러 목록에서 고르세요";
            status.style.color = WarningColor;
        }
        box.Add(status);
        return box;
    }

    private void PickStageId(VisualElement activator, string propertyPath)
    {
        if (_selectedObject == null || EnsureStageCatalog() == false)
            return;

        _selectedObject.Update();
        SerializedProperty property = _selectedObject.FindProperty(propertyPath);
        if (property == null)
            return;

        var items = new List<EditorSearchPicker.Item>(_stageInfos.Count);
        for (int i = 0; i < _stageInfos.Count; i++)
        {
            StageInfoData info = _stageInfos[i];
            items.Add(new EditorSearchPicker.Item(info.StageId.ToString(), $"{info.DisplayName} · 맵 {info.MapDataKey}", info.StageId));
        }

        Rect rect = GUIUtility.GUIToScreenRect(activator.worldBound);
        EditorSearchPicker.Show(rect, $"조건으로 읽을 Stage — {_stageCatalogPath} 기준", items, property.intValue, item =>
        {
            if (activator.panel == null || _selectedObject == null) // 팝업이 떠 있는 사이 패널이 다시 그려졌으면 무시
                return;

            _selectedObject.Update();
            SerializedProperty target = _selectedObject.FindProperty(propertyPath);
            if (target == null)
                return;

            target.intValue = (int)item.Payload;
            _selectedObject.ApplyModifiedProperties();
            Undo.SetCurrentGroupName("StageId 변경");
            OnNodeStructureChanged(); // 미저장 판정 · 검사 예약 + 버튼 글자와 Stage 설명을 새 값에 맞게 다시 그린다
        });
    }
    #endregion

    #region 검사 (RunValidationNow가 호출)
    /// <summary>이 Set에서 Stage 목록에 없는 StageId를 고른 스테이지 · 라운드 조건을 경고로 더한다 (묶음 조건 안쪽 포함). Stage 목록을 읽지 못했으면 아무것도 알리지 않는다.</summary>
    private void AddStageLinkEntries(InteractionSetAsset asset)
    {
        if (EnsureStageCatalog() == false)
            return;

        _referenceScratch.Clear();
        InteractionReferenceScanner.Collect(asset.Set, null, _referenceScratch);
        string id = asset.Set.Id ?? "";

        for (int i = 0; i < _referenceScratch.StageReads.Count; i++)
        {
            InteractionStageRead read = _referenceScratch.StageReads[i];
            if (FindStageInfo(read.StageId) != null)
                continue;

            string nested = read.IsNested ? " 안쪽" : "";
            AddEntry(asset, $"{id}[{read.InteractionIndex}]: Conditions[{read.ConditionIndex}]{nested} — Stage 목록에 없는 StageId {read.StageId}. 이 조건은 항상 거짓",
                false, read.InteractionIndex);
        }
    }
    #endregion

    #region Stage 목록 읽기
    /// <summary>Stage 목록 파일을 찾아 읽는다 — 파일이 바뀌었을 때만 다시 읽는다. 쓸 수 있는 Stage가 하나라도 있으면 true.</summary>
    private bool EnsureStageCatalog()
    {
        if (_stageCatalogPath == null || File.Exists(_stageCatalogPath) == false)
            _stageCatalogPath = FindStageCatalogPath();

        if (_stageCatalogPath == null)
        {
            _stageCatalogReadPath = null;
            _stageCatalogValid = false;
            _stageInfos.Clear();
            return false;
        }

        DateTime writeTime = File.GetLastWriteTimeUtc(_stageCatalogPath);
        if (_stageCatalogReadPath == _stageCatalogPath && writeTime == _stageCatalogWriteTime)
            return _stageCatalogValid;

        _stageCatalogReadPath = _stageCatalogPath;
        _stageCatalogWriteTime = writeTime;
        _stageCatalogErrors.Clear();
        try
        {
            _stageCatalogValid = StageCatalog.TryParse(File.ReadAllText(_stageCatalogPath), _stageInfos, _stageCatalogErrors);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) // 다른 프로그램이 쓰는 중 · 권한 없음 — 다음 호출에서 다시 읽는다
        {
            _stageCatalogReadPath = null;
            _stageCatalogValid = false;
            _stageInfos.Clear();
        }
        return _stageCatalogValid;
    }

    /// <summary>프로젝트에서 이름이 StageCatalog.json인 TextAsset을 찾는다. 없으면 null.</summary>
    private static string FindStageCatalogPath()
    {
        string[] guids = AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(StageCatalogFileName) + " t:TextAsset");
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (string.Equals(Path.GetFileName(path), StageCatalogFileName, StringComparison.Ordinal))
                return path;
        }
        return null;
    }

    /// <summary>마지막으로 읽은 Stage 목록에서 StageId로 찾는다 (선형 — Stage는 수십 개 수준). 없으면 null.</summary>
    private StageInfoData FindStageInfo(int stageId)
    {
        for (int i = 0; i < _stageInfos.Count; i++)
        {
            if (_stageInfos[i].StageId == stageId)
                return _stageInfos[i];
        }
        return null;
    }
    #endregion
}
