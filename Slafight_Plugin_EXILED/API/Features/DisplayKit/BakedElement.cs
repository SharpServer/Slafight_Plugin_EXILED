using System;
using System.Collections.Generic;
using global::DisplayKit.Data;
using global::DisplayKit.Elements;
using global::DisplayKit.Interfaces;
using Mirror;
using UnityEngine.UIElements;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// 出したあと変わらない要素の木を、送信する形のまま持ちます。
/// </summary>
/// <remarks>
/// 要素 1 つの生成と直列化は重い (約 11 KB のゴミが出る) ので、字形のように同じ木を何度も出すものは 1 度だけ作って使い回す。
/// 中身は識別子を持たないので、書き換えも、親だけを <c>Remove</c> することもできない。動かすのは親か画面ごとにする。
/// </remarks>
internal sealed class BakedElement(IDisplayElement parent, byte[] data) : IDisplayElement
{
    private static readonly Dictionary<string, byte[]> Cache = new(StringComparer.Ordinal);

    /// <summary>木を足します。<paramref name="key"/> が同じなら、最初に組み立てたものをそのまま使います。</summary>
    public static void Add(IDisplayElement parent, string key, Action<DisplayElement> build)
    {
        if (!Cache.TryGetValue(key, out byte[] data))
            Cache[key] = data = Bake(build);

        parent.Children.Add(new BakedElement(parent, data));
    }

    private static byte[] Bake(Action<DisplayElement> build)
    {
        DisplayCanvas scratch = DisplayCanvas.Create();
        try
        {
            DisplayElement element = new(scratch);
            build(element);
            ClearIds(element);

            using NetworkWriterPooled writer = NetworkWriterPool.Get();
            element.InternalSerialize(writer, initial: true);
            return writer.ToArray();
        }
        finally
        {
            scratch.Destroy();
        }
    }

    /// <summary>識別子は画面の中で重ねられないので、使い回す木からは外します。</summary>
    private static void ClearIds(DisplayElement element)
    {
        foreach (IDisplayElement child in element.Children)
            ClearIds((DisplayElement)child);

        element.Id = null;
    }

    void IDisplayElement.InternalSerialize(NetworkWriter writer, bool initial) => writer.WriteBytes(data, 0, data.Length);

    void IDisplayElement.CheckChanges(ref int changes, ref NetworkWriterPooled writer)
    {
    }

    void IDisplayElement.SetDirty(ulong flag, bool value, bool notNullable)
    {
    }

    void IDisplayElement.ResetDirty()
    {
    }

    void IDisplayElement.Remove(bool first)
    {
    }

    int? IDisplayElement.Id => null;

    int IDisplayElement.Hash => 0;

    bool IDisplayElement.HasChanges => false;

    bool IDisplayElement.IsLoaded { get; set; }

    DisplayCanvas IDisplayElement.Root { get; set; } = parent.Root;

    IDisplayElement IDisplayElement.Parent { get; set; } = parent;

    List<IDisplayElement> IDisplayElement.Children { get; set; } = [];

    bool IDisplayElement.IsDirty(ulong flag) => false;

    bool IDisplayElement.IsNotNull(ulong flag) => false;

    // ここから下は、中身を読み書きする側 (クライアントと編集) だけが使う。
    VisualElement IDisplayElement.BaseElement => throw Sealed();
    DisplayData IDisplayElement.Display => throw Sealed();
    PositionData IDisplayElement.Position => throw Sealed();
    FlexData IDisplayElement.Flex => throw Sealed();
    AlignData IDisplayElement.Align => throw Sealed();
    SizeData IDisplayElement.Size => throw Sealed();
    SpacingData IDisplayElement.Spacing => throw Sealed();
    BackgroundData IDisplayElement.Background => throw Sealed();
    BorderData IDisplayElement.Border => throw Sealed();
    TransformData IDisplayElement.Transform => throw Sealed();
    TextData IDisplayElement.Text => throw Sealed();

    void IDisplayElement.InternalPrepare() => throw Sealed();

    void IDisplayElement.InternalInitialize() => throw Sealed();

    void IDisplayElement.InternalDeserialize(NetworkReader reader, bool initial) => throw Sealed();

    private static NotSupportedException Sealed() => new("直列化済みの要素は読み書きできません。");
}
