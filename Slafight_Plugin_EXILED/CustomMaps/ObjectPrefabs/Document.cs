using System;
using System.Collections.Generic;
using System.Reflection;
using Exiled.API.Features;
using LabApi.Events.Arguments.PlayerEvents;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomMaps.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using Player = Exiled.API.Features.Player;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

/// <summary>
/// インタラクトで文書本文を Hint 表示する ObjectPrefab。
/// Option: SchematicName / ShowModel / InteractionDuration / DocumentType
/// </summary>
public class Document : ObjectPrefab
{
    private const string SchematicNameOption = "SchematicName";
    private const string DefaultSchematicName = "Document";
    private const float DefaultInteractionDuration = 3f;

    private string _modelSchematicName = DefaultSchematicName;
    private bool _showModel = true;
    private float _interactionDuration = DefaultInteractionDuration;
    private InteractableHandle? _interactable;

    /// <summary>この Document の種類。DocumentDictionary から本文を引く際に使用します。</summary>
    public DocumentType DocumentType { get; set; } = DocumentType.Scp033;

    /// <summary>表示に使うスキマティック名。保存/マーカー Option では SchematicName として扱います。</summary>
    public string ModelSchematicName
    {
        get => _modelSchematicName;
        set => SetModelSchematicName(value);
    }

    /// <summary>モデル (Schematic) を表示するかどうか。false の場合はインタラクタブルのみ生成します。</summary>
    public bool ShowModel
    {
        get => _showModel;
        set
        {
            if (_showModel == value)
                return;

            _showModel = value;
            RefreshModel();
        }
    }

    /// <summary>Document を読み取るための長押し時間 (秒)。</summary>
    public float InteractionDuration
    {
        get => _interactionDuration;
        set
        {
            float normalized = NormalizeInteractionDuration(value);
            if (Math.Abs(_interactionDuration - normalized) < 0.0001f)
                return;

            _interactionDuration = normalized;
            ApplyInteractionDuration();
        }
    }

    private bool ShouldSpawnModel => _showModel && !string.IsNullOrWhiteSpace(_modelSchematicName);

    protected override void OnCreate()
    {
        RefreshModel();
    }

    protected override void OnSetup()
    {
        UnsubscribeInteractable();
        _interactable = AddInteractable(duration: _interactionDuration, scale: Vector3.one * 0.75f);
        _interactable.Interacted += OnDocumentInteracted;
    }

    protected override void OnDestroy()
    {
        UnsubscribeInteractable();
        base.OnDestroy();
    }

    protected override void OnRoundRestarting()
    {
        UnsubscribeInteractable();
        base.OnRoundRestarting();
    }

    private void OnDocumentInteracted(Player player, PlayerSearchedToyEventArgs ev)
    {
        if (player == null || !player.IsSafePlayer())
            return;

        Vector3 pos = Schematic?.Position ?? Position;
        SpeakerApi.Play(AudioPaths.Items.Pickup, $"document_{ObjectInstanceID}", pos, destroyOnEnd: true, isSpatial: false, maxDistance: 2.5f, minDistance: 0f);
        player.ShowHint(DocumentDictionary.Get(DocumentType), ServerSpecificUserSettings.GetDocumentHintDuration(player));
    }

    private void UnsubscribeInteractable()
    {
        if (_interactable == null)
            return;

        _interactable.Interacted -= OnDocumentInteracted;
        _interactable = null;
    }

    public override Dictionary<string, string> CollectOptions()
    {
        Dictionary<string, string> options = base.CollectOptions();
        options[SchematicNameOption] = _modelSchematicName;
        return options;
    }

    public override void ApplyOptions(Dictionary<string, string> options)
    {
        if (options == null || options.Count == 0)
            return;

        foreach (KeyValuePair<string, string> option in options)
        {
            if (IsSchematicNameOption(option.Key))
                SetModelSchematicName(option.Value);
        }

        base.ApplyOptions(options);
    }

    protected override bool IsAutomaticOptionProperty(PropertyInfo property)
        => !string.Equals(property.Name, nameof(ModelSchematicName), StringComparison.Ordinal) &&
           base.IsAutomaticOptionProperty(property);

    private void SetModelSchematicName(string? schematicName)
    {
        string normalized = schematicName?.Trim() ?? string.Empty;
        if (string.Equals(_modelSchematicName, normalized, StringComparison.Ordinal))
            return;

        _modelSchematicName = normalized;
        RefreshModel();
    }

    private void RefreshModel()
    {
        if (string.IsNullOrEmpty(ObjectInstanceID))
            return;

        if (!ShouldSpawnModel)
        {
            if (Schematic == null)
                return;

            DestroyManagedSchematic();
            SyncManagedObjects();
            return;
        }

        try
        {
            SpawnManagedSchematic(_modelSchematicName);
        }
        catch (Exception e)
        {
            Log.Warn($"[Document] Failed to spawn schematic '{_modelSchematicName}': {e.Message}");
            SyncManagedObjects();
        }
    }

    private void ApplyInteractionDuration()
    {
        foreach (InteractableHandle handle in Interactables)
        {
            if (!handle.Toy.IsDestroyed)
                handle.Toy.InteractionDuration = _interactionDuration;
        }
    }

    private static bool IsSchematicNameOption(string key) => NormalizeOptionKey(key) switch
    {
        "schematic" or "schematicname" or "model" or "modelschematic" or "modelschematicname" => true,
        _ => false,
    };

    private static string NormalizeOptionKey(string key)
        => (key ?? string.Empty).Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();

    private static float NormalizeInteractionDuration(float value)
        => float.IsNaN(value) || float.IsInfinity(value) ? DefaultInteractionDuration : Math.Max(0f, value);
}
