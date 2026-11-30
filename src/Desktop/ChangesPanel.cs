using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Harness.Core;
using Harness.Desktop;

/// <summary>
/// Contextual Changes inspector panel (S13 + S14b) that renders a read-only
/// <see cref="GitChangesReport"/>: worktree identity, comparison label, classified
/// staged/unstaged/untracked paths, truncation/empty notes, and a bounded unified diff.
/// </summary>
internal sealed class ChangesPanel : DockPanel
{
    private readonly TextBlock scopeHeading = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock scopeSummary = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 6) };
    private readonly TextBlock notesBlock = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
    private readonly ListBox entryList = new() { MinHeight = 84, MaxHeight = 160, Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBox diffView = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontFamily = new FontFamily("Consolas"),
        FontSize = 12,
        Padding = new Thickness(6),
        MinHeight = 120
    };
    private readonly Button refreshButton = new() { Content = "Refresh changes", Padding = new Thickness(8, 3, 8, 3) };
    private GitChangesReport? currentReport;

    public event Action? RefreshRequested;

    public Control PrimaryFocusTarget => entryList;

    public ChangesPanel(ThemePalette palette)
    {
        Margin = new Thickness(6);
        AutomationProperties.SetName(this, "Git changes panel");
        AutomationProperties.SetName(entryList, "Changed files");
        AutomationProperties.SetName(diffView, "Unified diff preview");
        AutomationProperties.SetName(refreshButton, "Refresh Git changes");

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(refreshButton, Dock.Right);
        header.Children.Add(refreshButton);
        header.Children.Add(scopeHeading);

        var top = new StackPanel();
        top.Children.Add(header);
        top.Children.Add(scopeSummary);
        top.Children.Add(notesBlock);
        top.Children.Add(entryList);

        DockPanel.SetDock(top, Dock.Top);
        Children.Add(top);
        Children.Add(diffView);

        refreshButton.Click += (_, _) => RefreshRequested?.Invoke();
        entryList.SelectionChanged += (_, _) => ShowSelectedPatch();

        ApplyTheme(palette);
        ShowEmpty("Select a Git project and open Changes to inspect its worktree.");
    }

    public void ApplyTheme(ThemePalette palette)
    {
        scopeHeading.Foreground = palette.Text;
        scopeSummary.Foreground = palette.Muted;
        notesBlock.Foreground = palette.WarningText;
        entryList.Background = palette.Surface;
        entryList.Foreground = palette.Text;
        entryList.BorderBrush = palette.Border;
        diffView.Background = palette.Surface;
        diffView.Foreground = palette.Text;
        diffView.BorderBrush = palette.Border;
    }

    public void ShowEmpty(string message)
    {
        currentReport = null;
        scopeHeading.Text = "Changes";
        scopeSummary.Text = message;
        notesBlock.Text = "";
        notesBlock.Visibility = Visibility.Collapsed;
        entryList.ItemsSource = Array.Empty<string>();
        diffView.Text = "";
    }

    public void Update(GitChangesReport? report, string? fallbackMessage = null)
    {
        if (report == null)
        {
            ShowEmpty(string.IsNullOrWhiteSpace(fallbackMessage)
                ? "No Git changes report available."
                : fallbackMessage);
            return;
        }

        currentReport = report;
        var shortHead = report.Scope.HeadCommit.Length > 12
            ? report.Scope.HeadCommit[..12]
            : report.Scope.HeadCommit;
        scopeHeading.Text = $"Changes · {report.Scope.Branch} ({shortHead})";
        scopeSummary.Text = $"{report.Scope.Root}\nScope: {report.Scope.ComparisonLabel} · {report.Entries.Length} path(s)" +
            (report.EntriesTruncated ? " (entries truncated)" : "") +
            (report.DiffTruncated ? " (diff truncated)" : "");

        if (report.Notes.Length > 0)
        {
            notesBlock.Text = string.Join(" · ", report.Notes);
            notesBlock.Visibility = Visibility.Visible;
        }
        else
        {
            notesBlock.Text = "";
            notesBlock.Visibility = Visibility.Collapsed;
        }

        var rows = report.Entries.Select(entry =>
        {
            var flags = entry.Binary ? " · binary" : "";
            var rename = entry.OldPath == null ? "" : $" (from {entry.OldPath})";
            return $"[{entry.Staging}] {entry.IndexStatus}{entry.WorkingTreeStatus} {entry.Path}{rename}{flags}";
        }).ToArray();

        entryList.ItemsSource = rows.Length == 0 ? new[] { "Clean worktree — no local changes." } : rows;
        if (rows.Length > 0)
            entryList.SelectedIndex = 0;
        ShowSelectedPatch();
    }

    private void ShowSelectedPatch()
    {
        if (currentReport == null)
        {
            diffView.Text = "";
            return;
        }
        if (currentReport.Entries.Length == 0)
        {
            diffView.Text = "Working tree matches HEAD.";
            return;
        }
        var selectedIndex = entryList.SelectedIndex;
        if (selectedIndex >= 0 && selectedIndex < currentReport.Entries.Length)
        {
            var entry = currentReport.Entries[selectedIndex];
            if (entry.Staging == "untracked")
            {
                diffView.Text = $"Untracked path: {entry.Path}\nUntracked files are listed separately and excluded from the whole-worktree vs HEAD patch.";
                return;
            }
            if (entry.Binary)
            {
                diffView.Text = $"Binary path: {entry.Path}\nBinary diff bytes are omitted.";
                return;
            }
            var filtered = ExtractFileDiff(currentReport.UnifiedDiff, entry.Path);
            if (!string.IsNullOrEmpty(filtered))
            {
                diffView.Text = filtered;
                return;
            }
        }
        diffView.Text = string.IsNullOrEmpty(currentReport.UnifiedDiff)
            ? "(No textual unified diff lines.)"
            : currentReport.UnifiedDiff;
    }

    private static string ExtractFileDiff(string unifiedDiff, string path)
    {
        if (string.IsNullOrEmpty(unifiedDiff)) return "";
        var normalized = path.Replace('\\', '/');
        var marker = $"diff --git a/{normalized} b/{normalized}";
        var lines = unifiedDiff.Split('\n');
        var capture = new StringBuilder();
        var active = false;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                if (active) break;
                if (line.Equals(marker, StringComparison.Ordinal) ||
                    line.EndsWith($" b/{normalized}", StringComparison.Ordinal))
                {
                    active = true;
                }
            }
            if (active) capture.AppendLine(line);
        }
        return capture.ToString().TrimEnd();
    }
}
