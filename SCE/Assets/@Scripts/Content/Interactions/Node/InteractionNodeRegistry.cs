using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>
/// 조건/효과 노드와 효과 안에 끼우는 부품(라운드 기믹의 주기)의 명시 등록소. 런타임 리플렉션은 등록 시 어트리뷰트 1회 읽기뿐.
/// 키는 [InteractionNode] 어트리뷰트에서만 온다
/// </summary>
public static class InteractionNodeRegistry
{
    public readonly struct NodeInfo
    {
        public readonly string Key;
        public readonly Type Type;
        public readonly string DisplayName;
        public readonly string Description;

        public NodeInfo(string key, Type type, string displayName, string description)
        {
            Key = key; Type = type; DisplayName = displayName; Description = description;
        }
    }

    private static readonly Dictionary<string, Func<InteractionCondition>> s_conditionFactories = new();
    private static readonly Dictionary<string, Func<InteractionEffect>> s_effectFactories = new();
    private static readonly Dictionary<string, Func<RoundEventPeriod>> s_periodFactories = new();
    private static readonly Dictionary<Type, string> s_keysByType = new();
    private static readonly List<NodeInfo> s_conditionInfos = new();
    private static readonly List<NodeInfo> s_effectInfos = new();
    private static readonly List<NodeInfo> s_periodInfos = new();

    /// <summary>에디터 툴용 목록</summary>
    public static IReadOnlyList<NodeInfo> ConditionInfos { get { return s_conditionInfos; } }
    public static IReadOnlyList<NodeInfo> EffectInfos { get { return s_effectInfos; } }
    public static IReadOnlyList<NodeInfo> PeriodInfos { get { return s_periodInfos; } }

    static InteractionNodeRegistry()
    {
        InteractionNodeCatalog.RegisterAll(); // 최초 접근 시 1회. 에디터/런타임 어느 쪽이 먼저 건드려도 안전.
    }

    #region Register Method
    public static void RegisterCondition<T>() where T : InteractionCondition, new()
    {
        Register<InteractionCondition, T>(s_conditionFactories, s_conditionInfos, "Condition");
    }

    public static void RegisterEffect<T>() where T : InteractionEffect, new()
    {
        Register<InteractionEffect, T>(s_effectFactories, s_effectInfos, "Effect");
    }

    /// <summary>효과 안에 끼우는 주기 부품 (라운드 기믹 효과의 period 칸)</summary>
    public static void RegisterPeriod<T>() where T : RoundEventPeriod, new()
    {
        Register<RoundEventPeriod, T>(s_periodFactories, s_periodInfos, "Period");
    }

    /// <summary>종류 하나(조건 · 효과 · 주기)의 등록 — 키는 [InteractionNode]에서 읽고, 같은 종류 안에서 키가 겹치면 등록하지 않는다.</summary>
    /// <param name="category">키가 겹쳤을 때 로그에 쓰는 종류 이름이다.</param>
    private static void Register<TBase, T>(Dictionary<string, Func<TBase>> factories, List<NodeInfo> infos, string category)
        where TBase : class
        where T : TBase, new()
    {
        NodeInfo info = ReadInfo(typeof(T));
        if (factories.ContainsKey(info.Key))
        {
            LogPrinter.LogError($"[InteractionNodeRegistry] {category} 키 중복 >> {info.Key} ({typeof(T).Name})");
            return;
        }
        factories.Add(info.Key, static () => new T());
        s_keysByType.Add(typeof(T), info.Key);
        infos.Add(info);
    }
    #endregion

    public static bool TryCreateCondition(string key, out InteractionCondition condition)
    {
        return TryCreate(s_conditionFactories, key, out condition);
    }

    public static bool TryCreateEffect(string key, out InteractionEffect effect)
    {
        return TryCreate(s_effectFactories, key, out effect);
    }

    public static bool TryCreatePeriod(string key, out RoundEventPeriod period)
    {
        return TryCreate(s_periodFactories, key, out period);
    }

    /// <summary>키로 새 인스턴스를 만든다. 키가 null이거나 등록되지 않았으면 false.</summary>
    private static bool TryCreate<TBase>(Dictionary<string, Func<TBase>> factories, string key, out TBase node) where TBase : class
    {
        if (key != null && factories.TryGetValue(key, out Func<TBase> factory))
        {
            node = factory();
            return true;
        }
        node = null;
        return false;
    }

    /// <summary>직렬화(에디터 저장) 시 타입 → 키</summary>
    public static bool TryGetKey(Type type, out string key)
    {
        return s_keysByType.TryGetValue(type, out key);
    }

    private static NodeInfo ReadInfo(Type type)
    {
        InteractionNodeAttribute attr = type.GetCustomAttribute<InteractionNodeAttribute>(false);
        Debug.Assert(attr != null, $"[InteractionNodeRegistry] {type.Name} 에 [InteractionNode] 어트리뷰트 없음");
        return new NodeInfo(attr.Key, type, attr.DisplayName, attr.Description);
    }
}