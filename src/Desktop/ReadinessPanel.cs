using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Harness.Core;
using Harness.Desktop;

/// <summary>
/// Contextual Readiness and Handoff panel (S05 + S06 + S14b) that displays
/// <see cref="ReadinessReport"/> from /doctor and <see cref="HandoffReport"/> from /handoff preview.
/// </summary>
internal sealed class ReadinessPanel : DockPanel
{
    private readonly TextBlock summaryText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
    private readonly ListBox probeList = new() { MinHeight = 90 };
    private readonly TextBlock handoffText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button runDoctor = new() { Content = "Run /doctor", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button previewHandoff = new() { Content = "Preview handoff", Padding = new Thickness(8, 3, 8, 3) };

    public event Action? DoctorRequested;
    public event Action? HandoffPreviewRequested;

    public Control PrimaryFocusTarget => probeList;

    public ReadinessPanel(ThemePalette palette)
    {
        Margin = new Thickness(6);
        AutomationProperties.SetName(this, "Readiness and handoff panel");
        AutomationProperties.SetName(probeList, "Readiness probe results");
        AutomationProperties.SetName(runDoctor, "Run readiness doctor");
        AutomationProperties.SetName(previewHandoff, "Preview portable handoff");

        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        actions.Children.Add(runDoctor);
        actions.Children.Add(previewHandoff);

        var header = new StackPanel();
        header.Children.Add(actions);
        header.Children.Add(summaryText);
        DockPanel.SetDock(header, Dock.Top);

        var handoffScroll = new ScrollViewer
        {
            Content = handoffText,
            MaxHeight = 140,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        DockPanel.SetDock(handoffScroll, Dock.Bottom);

        Children.Add(header);
        Children.Add(handoffScroll);
        Children.Add(probeList);

        runDoctor.Click += (_, _) => DoctorRequested?.Invoke();
        previewHandoff.Click += (_, _) => HandoffPreviewRequested?.Invoke();

        summaryText.Text = "Run /doctor to probe task prerequisites or preview a portable handoff.";
        probeList.ItemsSource = new[] { "No readiness probes run in this view yet." };
        handoffText.Text = "";
        ApplyTheme(palette);
    }

    public void ApplyTheme(ThemePalette palette)
    {
        summaryText.Foreground = palette.Muted;
        probeList.Background = palette.Surface;
        probeList.Foreground = palette.Text;
        probeList.BorderBrush = palette.Border;
        handoffText.Foreground = palette.Text;
    }

    public void UpdateReadiness(ReadinessReport? report, string? fallbackMessage)
    {
        if (report == null)
        {
            summaryText.Text = string.IsNullOrWhiteSpace(fallbackMessage) ? "No readiness report available." : fallbackMessage;
            return;
        }
        var blocked = string.IsNullOrWhiteSpace(report.BlockedQualification)
            ? ""
            : $"\nBlocked: {report.BlockedQualification}";
        summaryText.Text = $"Identity: {report.Identity} · Runnable: {report.Runnable.Length} · Held: {report.Holds.Length}{blocked}";
        var rows = report.Probes.Select(probe =>
            $"[{(probe.Ready ? "READY" : "HELD")}] {probe.Target} · {probe.Prerequisite} ({probe.Probe}) · {probe.Detail}" +
            (string.IsNullOrWhiteSpace(probe.Remediation) ? "" : $" · Remediation: {probe.Remediation}")).ToArray();
        probeList.ItemsSource = rows.Length == 0 ? new[] { "No planned tasks to probe." } : rows;
    }

    public void UpdateHandoff(HandoffReport? report, string? fallbackMessage)
    {
        if (report == null)
        {
            handoffText.Text = string.IsNullOrWhiteSpace(fallbackMessage) ? "" : $"Handoff: {fallbackMessage}";
            return;
        }
        var blockers = report.Blockers.Length == 0 ? "none" : string.Join("; ", report.Blockers);
        handoffText.Text =
            $"Handoff preview · Run {report.RunId:D} ({report.Lifecycle})\n" +
            $"Tested: {report.TestedCommit ?? "unknown"} · Integrated: {report.IntegratedCommit ?? "unknown"} · Blockers: {blockers}\n" +
            $"Resume step: {report.ResumeStep}";
    }
}
