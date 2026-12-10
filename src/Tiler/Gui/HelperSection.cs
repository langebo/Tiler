using Gtk;
using Tiler.Config;

namespace Tiler.Gui;

/// <summary>
/// The Helper frame (docs/features/settings-dialog.md § Dialog scope 3): one status line, the
/// pre-consent explainer, *Install/Reinstall helper* and *Uninstall helper*, and the result inline.
/// Every decision lives in <see cref="HelperController"/>; this module only paints it, so the
/// bindings surface stays auditable.
/// </summary>
internal sealed class HelperSection
{
    private const string WORKING = "working…";
    private const string WAITING = "waiting for the shell to load the extension…";

    private readonly HelperController _controller;
    private readonly GSettingsConfig _config;
    private readonly TileIcons.SeverityDot _dot;
    private readonly Label _detail;
    private readonly Box _explainer;
    private readonly Button _install;
    private readonly Button _remove;
    private readonly Label _message;
    private readonly Label _restart;

    public HelperSection(HelperController controller, GSettingsConfig config)
    {
        _controller = controller;
        _config = config;

        _dot = new TileIcons.SeverityDot(Placeholder.Severity);
        _detail = Label.New("");
        _detail.SetXalign(0f);
        _detail.SetHexpand(true);
        _detail.SetWrap(true);
        Apply(Placeholder);

        var status = Box.New(Orientation.Horizontal, Layout.COLUMN_SPACING);
        status.Append(TileIcons.SubsystemIcon(Subsystem.Helper, Align.Start));
        status.Append(_dot.Widget);
        status.Append(_detail);

        _explainer = Explainer();
        _explainer.SetVisible(_controller.ShowExplainer);

        // Install is the frame's own action; uninstall is reversible (a reinstall asks nothing again).
        _install = Button.NewWithLabel("Install/Reinstall helper");
        _install.AddCssClass("suggested-action");
        _install.OnClicked += (_, _) => RunAsync(_controller.InstallAsync);
        _remove = Button.NewWithLabel("Uninstall helper");
        _remove.OnClicked += (_, _) => RunAsync(_ => _controller.RemoveAsync());

        var buttons = Box.New(Orientation.Horizontal, Layout.ROW_SPACING);
        buttons.Append(_install);
        buttons.Append(_remove);

        _message = Label.New("");
        _message.SetXalign(0f);
        _message.SetWrap(true);
        _restart = Label.New(HelperController.RESTART_INSTRUCTION);
        _restart.SetXalign(0f);
        _restart.SetWrap(true);
        _restart.SetVisible(false);

        Root.Append(status);
        Root.Append(_explainer);
        Root.Append(buttons);
        Root.Append(_message);
        Root.Append(_restart);

        _config.KeyChanged += OnKeyChanged;
    }

    public Box Root { get; } = Box.New(Orientation.Vertical, Layout.ROW_SPACING);

    // The row before the first gather lands, the same placeholder the Status section starts from.
    private static StatusRow Placeholder =>
        StatusModel.Placeholder.First(row => row.Label == nameof(Subsystem.Helper));

    /// <summary>
    /// Called when the window goes away: GTK4 emits `destroy` for toplevels only, so a nested
    /// widget's own destroy never arrives and the subscription would outlive every window.
    /// </summary>
    public void Detach() => _config.KeyChanged -= OnKeyChanged;

    /// <summary>Repaint the status line from a doctor gather — at open and on every 5 s refresh.</summary>
    public void Render(IReadOnlyList<DoctorRow> rows) => Apply(HelperController.Compose(rows));

    private void OnKeyChanged(string key) => _explainer.SetVisible(_controller.ShowExplainer);

    private void RunAsync(Func<Action<TimeSpan>?, Task<HelperActionResult>> action)
    {
        SetBusy(true);
        _ = Task.Run(async () =>
        {
            // The install's continuation runs off the main loop, so every widget write hops back.
            var result = await action(elapsed => GLib.Functions.IdleAdd(0, () =>
            {
                _message.SetLabel($"{WAITING} {elapsed.TotalSeconds:F0} s");
                return false;
            })).ConfigureAwait(false);

            GLib.Functions.IdleAdd(0, () =>
            {
                _message.SetLabel(string.Join("\n", result.Lines));
                _restart.SetVisible(result.RestartNeeded);
                _explainer.SetVisible(_controller.ShowExplainer);
                SetBusy(false);
                return false;
            });
        });
    }

    private void SetBusy(bool busy)
    {
        _install.SetSensitive(!busy);
        _remove.SetSensitive(!busy);
        if (busy)
        {
            _message.SetLabel(WORKING);
            _restart.SetVisible(false);
        }
    }

    private void Apply(StatusRow row)
    {
        _dot.SetSeverity(row.Severity);
        _detail.SetText(row.Detail);
        _detail.SetTooltipText(row.Tooltip);
    }

    private static Box Explainer()
    {
        var box = Box.New(Orientation.Vertical, Layout.ROW_SPACING);
        foreach (var line in HelperController.ExplainerLines)
        {
            var label = Label.New(line);
            label.SetXalign(0f);
            label.SetWrap(true);
            box.Append(label);
        }

        var link = LinkButton.New(HelperController.REPO_URL);
        link.SetHalign(Align.Start);
        box.Append(link);
        return box;
    }
}
