using EventLens.Core.Models;

namespace EventLens.Core.Services;

public static class ChannelTreeBuilder
{
    private static readonly string[] CoreWindowsLogs =
    [
        "Application",
        "Security",
        "Setup",
        "System",
        "ForwardedEvents",
        "HardwareEvents",
        "Windows PowerShell"
    ];

    public static IReadOnlyList<ChannelNode> BuildTree(IEnumerable<string> logNames)
    {
        var allNames = logNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var coreSet = new HashSet<string>(CoreWindowsLogs, StringComparer.OrdinalIgnoreCase);

        var windowsLogsRoot = new ChannelNode
        {
            Name = "Windows Logs",
            FullPath = "__category:WindowsLogs",
            Kind = ChannelNodeKind.Category,
            IsExpanded = true
        };

        foreach (string coreName in CoreWindowsLogs)
        {
            if (allNames.Contains(coreName, StringComparer.OrdinalIgnoreCase))
            {
                windowsLogsRoot.Children.Add(new ChannelNode
                {
                    Name = coreName,
                    FullPath = coreName,
                    Kind = ChannelNodeKind.Channel,
                    RequiresElevation = IsLikelyProtected(coreName)
                });
            }
        }

        var appServicesRoot = new ChannelNode
        {
            Name = "Applications & Services Logs",
            FullPath = "__category:ApplicationsAndServices",
            Kind = ChannelNodeKind.Category,
            IsExpanded = false
        };

        var remaining = allNames
            .Where(n => !coreSet.Contains(n))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

        foreach (string channelPath in remaining)
        {
            InsertChannelIntoTree(appServicesRoot, channelPath);
        }

        return [windowsLogsRoot, appServicesRoot];
    }

    private static bool IsLikelyProtected(string channelPath) =>
        string.Equals(channelPath, "Security", StringComparison.OrdinalIgnoreCase) ||
        channelPath.Contains("/Security", StringComparison.OrdinalIgnoreCase) ||
        channelPath.StartsWith("Microsoft-Windows-Security-", StringComparison.OrdinalIgnoreCase);

    private static void InsertChannelIntoTree(ChannelNode root, string channelPath)
    {
        string[] slashParts = channelPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (slashParts.Length == 0)
        {
            return;
        }

        var segments = new List<string>();
        if (slashParts[0].StartsWith("Microsoft-Windows-", StringComparison.OrdinalIgnoreCase))
        {
            segments.Add("Microsoft");
            segments.Add("Windows");
            string remainder = slashParts[0]["Microsoft-Windows-".Length..];
            if (!string.IsNullOrWhiteSpace(remainder))
            {
                segments.Add(remainder);
            }
        }
        else if (slashParts[0].StartsWith("Microsoft-", StringComparison.OrdinalIgnoreCase))
        {
            segments.Add("Microsoft");
            string remainder = slashParts[0]["Microsoft-".Length..];
            if (!string.IsNullOrWhiteSpace(remainder))
            {
                segments.Add(remainder);
            }
        }
        else
        {
            segments.Add(slashParts[0]);
        }

        for (int i = 1; i < slashParts.Length; i++)
        {
            segments.Add(slashParts[i]);
        }

        ChannelNode current = root;
        for (int i = 0; i < segments.Count; i++)
        {
            string segment = segments[i];
            bool isLeaf = i == segments.Count - 1;

            if (isLeaf)
            {
                current.Children.Add(new ChannelNode
                {
                    Name = segment,
                    FullPath = channelPath,
                    Kind = ChannelNodeKind.Channel,
                    RequiresElevation = IsLikelyProtected(channelPath)
                });
            }
            else
            {
                string folderKey = $"{current.FullPath}/{segment}";
                var existing = current.Children.FirstOrDefault(
                    c => c.Kind == ChannelNodeKind.Category &&
                         string.Equals(c.Name, segment, StringComparison.OrdinalIgnoreCase));

                if (existing is null)
                {
                    existing = new ChannelNode
                    {
                        Name = segment,
                        FullPath = folderKey,
                        Kind = ChannelNodeKind.Category,
                        IsExpanded = false
                    };
                    current.Children.Add(existing);
                }

                current = existing;
            }
        }
    }

    public static void ApplyFilter(IEnumerable<ChannelNode> roots, string filterText)
    {
        bool hasFilter = !string.IsNullOrWhiteSpace(filterText);
        string query = filterText.Trim();

        foreach (var root in roots)
        {
            FilterRecursive(root, query, hasFilter);
        }
    }

    private static bool FilterRecursive(ChannelNode node, string query, bool hasFilter)
    {
        if (node.Kind != ChannelNodeKind.Category)
        {
            bool match = !hasFilter
                || node.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || node.FullPath.Contains(query, StringComparison.OrdinalIgnoreCase);
            node.IsVisible = match;
            return match;
        }

        bool anyChildVisible = false;
        foreach (var child in node.Children)
        {
            if (FilterRecursive(child, query, hasFilter))
            {
                anyChildVisible = true;
            }
        }

        node.IsVisible = anyChildVisible;
        if (hasFilter && anyChildVisible)
        {
            node.IsExpanded = true;
        }
        else if (!hasFilter && node.FullPath == "__category:ApplicationsAndServices")
        {
            node.IsExpanded = false;
        }

        return anyChildVisible;
    }

    public static IReadOnlyList<ChannelNode> GetCheckedChannels(IEnumerable<ChannelNode> roots)
    {
        var checkedNodes = new List<ChannelNode>();
        foreach (var root in roots)
        {
            CollectChecked(root, checkedNodes);
        }
        return checkedNodes;
    }

    public static void ClearAllChecked(IEnumerable<ChannelNode> roots)
    {
        foreach (var root in roots)
        {
            ClearCheckedRecursive(root);
        }
    }

    private static void CollectChecked(ChannelNode node, List<ChannelNode> target)
    {
        if (node.Kind == ChannelNodeKind.Channel && node.IsChecked)
        {
            target.Add(node);
        }

        foreach (var child in node.Children)
        {
            CollectChecked(child, target);
        }
    }

    private static void ClearCheckedRecursive(ChannelNode node)
    {
        if (node.IsChecked)
        {
            node.IsChecked = false;
        }

        foreach (var child in node.Children)
        {
            ClearCheckedRecursive(child);
        }
    }
}
