using Gtk;
using Tiler.Config;
using Tiler.Engine;

namespace Tiler.Gui;

/// <summary>
/// The Shortcuts frame (docs/features/settings-dialog.md § Dialog scope 2): one switch and one
/// press-your-keys box per position, both writing through on the spot, plus the two confirmed footer
/// actions. The semantics live in <see cref="ShortcutsController"/>; only this module (besides
/// <see cref="DialogShell"/>) touches GTK, so the bindings surface stays auditable.
/// </summary>
internal sealed class ShortcutsSection
{
    private const string HINT = "Use Ctrl, Alt or Super with a supported key, such as a letter, digit or arrow.";
    private const string WAITING = "Waiting for a combination — press it now, or Escape to clear this row.";
    private const string DISABLED = "Disabled";

    private readonly ShortcutsController _controller;
    private readonly GSettingsConfig _config;
    private readonly Box _root;
    private readonly Grid _grid;
    private readonly Label _footerStatus;
    private readonly Dictionary<Position, Row> _rows = [];

    // Set while repainting: a programmatic switch update emits state-set too, and that echo must not
    // be written through as a user toggle.
    private bool _painting;

    // At most one row captures keys at a time, and only after the user asked it to: a box left listening
    // would rewrite a binding on any later keystroke meant for something else (TL-506 defect E).
    private Position? _armed;

    public ShortcutsSection(ShortcutsController controller, GSettingsConfig config)
    {
        _controller = controller;
        _config = config;
        _root = Box.New(Orientation.Vertical, Layout.ROW_SPACING);
        _grid = Grid.New();
        _grid.SetColumnSpacing(Layout.COLUMN_SPACING);
        _grid.SetRowSpacing(Layout.ROW_SPACING);
        _footerStatus = Label.New("");
        _footerStatus.SetWrap(true);
        _footerStatus.SetXalign(0f);

        _root.Append(_grid);
        var index = 0;
        foreach (var position in ConfigDefaults.Positions)
        {
            _rows[position] = AppendRow(position, index++);
        }

        _root.Append(Footer());
        _root.Append(_footerStatus);
        Refresh();

        _config.KeyChanged += OnKeyChanged;
    }

    public Widget Root => _root;

    /// <summary>
    /// Called when the window goes away: GTK4 emits `destroy` for toplevels only, so a nested
    /// widget's own destroy never arrives and the subscription would outlive every window.
    /// </summary>
    public void Detach() => _config.KeyChanged -= OnKeyChanged;

    /// <summary>Repaint every row from the stores — after our own edit and after someone else's.</summary>
    public void Refresh()
    {
        foreach (var state in _controller.Refresh())
        {
            Apply(state);
        }
    }

    private void OnKeyChanged(string key) => Refresh();

    private Row AppendRow(Position position, int index)
    {
        var toggle = Switch.New();
        toggle.SetValign(Align.Center);
        toggle.SetHalign(Align.End);
        // state-set, not activate: GTK emits it before applying the new state (with `active` already
        // updated) and ::activate does not fire for a real click at all.
        toggle.OnStateSet += (_, args) => OnToggle(position, args.State);

        // A button is focusable and Tab-reachable, so the capture box is usable by mouse and keyboard
        // alike; the key controller runs in the capture phase to see the press before the button
        // consumes Space/Return as its own activation — which is how an unarmed box is opened from the
        // keyboard, so an unarmed row must let those presses through.
        var capture = Button.NewWithLabel(DISABLED);
        capture.SetHexpand(true);
        capture.OnClicked += (_, _) => Arm(position);
        var keys = EventControllerKey.New();
        keys.SetPropagationPhase(PropagationPhase.Capture);
        keys.OnKeyPressed += (_, args) => OnKeyPressed(position, args.Keyval, (uint)args.State);
        capture.AddController(keys);

        var name = Label.New(PositionNames.Display(position));
        name.SetHalign(Align.Start);

        var conflict = new TileIcons.SeverityDot(DoctorSeverity.Amber);
        conflict.Widget.SetVisible(false);
        var hint = Label.New("");
        hint.SetHalign(Align.Start);
        hint.SetWrap(true);

        // One grid for all eleven rows: glyph, name, capture, switch and conflict share their column
        // geometry, so the cells line up. The hint sits on the row below, under the capture cell it explains.
        _grid.Attach(TileIcons.PositionIcon(position, Align.Center), 0, index * 2, 1, 1);
        _grid.Attach(name, 1, index * 2, 1, 1);
        _grid.Attach(capture, 2, index * 2, 1, 1);
        _grid.Attach(toggle, 3, index * 2, 1, 1);
        _grid.Attach(conflict.Widget, 4, index * 2, 1, 1);
        _grid.Attach(hint, 2, index * 2 + 1, 3, 1);

        return new Row(toggle, capture, hint, conflict);
    }

    private bool OnToggle(Position position, bool enabled)
    {
        if (!_painting)
        {
            Report(() => Apply(_controller.Toggle(position, enabled)));
        }

        return false; // let GTK apply the state; Apply already holds the controller's answer
    }

    /// <summary>Clicking the box arms that row (and with it disarms any other): one capture per arm.</summary>
    private void Arm(Position position)
    {
        if (_armed == position)
        {
            return;
        }

        Disarm();
        _armed = position;
        _rows[position].Hint.SetLabel(WAITING);
    }

    private void Disarm()
    {
        if (_armed is { } armed)
        {
            _rows[armed].Hint.SetLabel("");
        }

        _armed = null;
    }

    private bool OnKeyPressed(Position position, uint keyval, uint state)
    {
        switch (CaptureArming.Decide(_armed == position, keyval, state, out var accelerator))
        {
            case CapturePress.PassThrough:
                return false;
            case CapturePress.Swallow:
                return true;
            case CapturePress.Reject:
                _rows[position].Hint.SetLabel(HINT);
                return true;
            case CapturePress.Clear:
                Disarm();
                Report(() => Apply(_controller.Clear(position)));
                return true;
            default:
                Disarm();
                Report(() => Apply(_controller.Capture(position, accelerator!)));
                return true;
        }
    }

    /// <summary>
    /// Runs one edit and shows a refused one in the frame: the manager throws rather than write over
    /// a stale shortcut list (TL-506), and an exception inside a GTK handler would only reach the log.
    /// </summary>
    private void Report(Action edit)
    {
        // A refusal must not outlive the edit that refused: a later success clears it, and the two
        // footer actions write their own line after this.
        _footerStatus.SetLabel("");
        try
        {
            edit();
        }
        catch (TilerException error)
        {
            _footerStatus.SetLabel(error.Detail);
        }
    }

    private void Apply(ShortcutsRowState state)
    {
        var row = _rows[state.Position];
        if (row.Toggle.GetState() != state.SwitchOn)
        {
            _painting = true;
            row.Toggle.SetActive(state.SwitchOn);
            _painting = false;
        }
        row.Capture.SetLabel(state.Binding.Length > 0 ? state.Binding : DISABLED);
        if (_armed != state.Position)
        {
            row.Hint.SetLabel("");
        }

        row.Conflict.Widget.SetVisible(state.ConflictOwner is not null);
        row.Conflict.Widget.SetTooltipText(state.ConflictOwner is { } owner ? $"In use by {owner}" : "");
    }

    private Widget Footer()
    {
        // Right-aligned at the bottom of the column: the section's own actions, not more content.
        var box = Box.New(Orientation.Horizontal, Layout.ROW_SPACING);
        box.SetHalign(Align.End);
        box.Append(Confirmed("Reset to defaults", "Reset all 11 shortcuts to their defaults?",
            "Reset", () => Report(() =>
            {
                var skipped = _controller.ResetToDefaults();
                _footerStatus.SetLabel(skipped.Count == 0
                    ? ""
                    : $"Skipped {string.Join(", ", skipped.Select(c => $"{PositionNames.Display(c.Position)} (in use by {c.Owner})"))}");
                Refresh();
            })));
        box.Append(Confirmed("Remove all Tiler shortcuts", "Remove all 11 Tiler shortcuts? Your bindings are kept.",
            "Remove all", () => Report(() =>
            {
                var removed = _controller.RemoveAll().Removed.Count;
                _footerStatus.SetLabel(removed == 0 ? "No Tiler shortcuts to remove" : $"Removed {removed}");
                Refresh();
            })));
        return box;
    }

    /// <summary>The confirm popover both footer actions need, since each writes to GSettings at once.</summary>
    private static Button Confirmed(string label, string question, string confirmLabel, Action action)
    {
        var button = Button.NewWithLabel(label);
        var popover = Popover.New();
        popover.SetParent(button);

        var confirm = Button.NewWithLabel(confirmLabel);
        confirm.OnClicked += (_, _) =>
        {
            popover.Popdown();
            action();
        };

        var cancel = Button.NewWithLabel("Cancel");
        cancel.OnClicked += (_, _) => popover.Popdown();

        var answers = Box.New(Orientation.Horizontal, Layout.ROW_SPACING);
        answers.Append(confirm);
        answers.Append(cancel);

        var body = Box.New(Orientation.Vertical, Layout.ROW_SPACING);
        body.SetMarginTop(Layout.FRAME_PADDING);
        body.SetMarginBottom(Layout.FRAME_PADDING);
        body.SetMarginStart(Layout.FRAME_PADDING);
        body.SetMarginEnd(Layout.FRAME_PADDING);
        body.Append(Label.New(question));
        body.Append(answers);
        popover.SetChild(body);

        button.OnClicked += (_, _) => popover.Popup();
        return button;
    }

    private sealed record Row(Switch Toggle, Button Capture, Label Hint, TileIcons.SeverityDot Conflict);
}
