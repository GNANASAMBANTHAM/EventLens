using System.Collections.ObjectModel;

namespace EventLens.Core.Models;

public enum ChannelNodeKind
{
    Category,
    Channel,
    File
}

public sealed class ChannelNode : ObservableObject
{
    private bool _isExpanded;
    private bool _isSelected;
    private bool _isChecked;
    private bool _isVisible = true;
    private long? _recordCount;
    private bool _requiresElevation;

    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public required ChannelNodeKind Kind { get; init; }
    public bool IsFileSource => Kind == ChannelNodeKind.File;
    public bool IsChannel => Kind == ChannelNodeKind.Channel;
    public ObservableCollection<ChannelNode> Children { get; } = [];

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }

    public bool IsVisible
    {
        get => _isVisible;
        set => SetProperty(ref _isVisible, value);
    }

    public long? RecordCount
    {
        get => _recordCount;
        set => SetProperty(ref _recordCount, value);
    }

    public bool RequiresElevation
    {
        get => _requiresElevation;
        set => SetProperty(ref _requiresElevation, value);
    }
}
