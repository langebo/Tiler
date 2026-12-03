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
    private const uint ESCAPE_KEYVAL = 0xff1b;
    private const string HINT = "use Ctrl, Alt or Super with a supported key, such as a letter, digit or arrow";
    private const string DISABLED = "Disabled";
    private const string AMBER_DOT = "<span foreground=\"#e5a50a\">●</span>";

    private readonly ShortcutsController _controller;
    private readonly GSettingsConfig _config;
    private readonly Box _root;
    private readonly Label _footerStatus;
    private readonly Dictionary<Position, Row> _rows = [];

    // Set while repainting: a programmatic switch update emits state-set too, and that echo must not
    // be written through as a user toggle.
    private bool _painting;

    public ShortcutsSection(ShortcutsController controller, GSettingsConfig config)
    {
        _controller = controller;
        _config = config;
        _root = Box.New(Orientation.Vertical, 6);
        _footerStatus = Label.New("");
        _footerStatus.SetWrap(true);

        foreach (var position in ConfigDefaults.Positions)
        {
            _rows[position] = AppendRow(position);
        }

        _root.Append(Footer());
        _root.Append(_footerStatus);
        Refresh();

        _config.KeyChanged += OnKeyChanged;
        _root.OnDestroy += (_, _) => _config.KeyChanged -= OnKeyChanged;
    }

    public Widget Root => _root;

    /// <summary>Repaint every row from the stores — after our own edit and after someone else's.</summary>
    public void Refresh()
    {
        foreach (var state in _controller.Refresh())
        {
            Apply(state);
        }
    }

    private void OnKeyChanged(string key) => Refresh();

    private Row AppendRow(Position position)
    {
        var toggle = Switch.New();
        toggle.SetValign(Align.Center);
        // state-set, not activate: GTK emits it before applying the new state (with `active` already
        // updated) and ::activate does not fire for a real click at all.
        toggle.OnStateSet += (_, args) => OnToggle(position, args.State);

        // A button is focusable and Tab-reachable, so the capture box is usable by mouse and keyboard
        // alike; the key controller runs in the capture phase to see the press before the button
        // consumes Space/Return as its own activation.
        var capture = Button.NewWithLabel(DISABLED);
        capture.SetHexpand(true);
        var keys = EventControllerKey.New();
        keys.SetPropagationPhase(PropagationPhase.Capture);
        keys.OnKeyPressed += (_, args) => OnKeyPressed(position, args.Keyval, (uint)args.State);
        capture.AddController(keys);

        var conflict = Label.New("");
        var hint = Label.New("");
        hint.SetHalign(Align.Start);
        hint.SetWrap(true);

        var line = Box.New(Orientation.Horizontal, 6);
        line.Append(Label.New(ConfigDefaults.Token(position)));
        line.Append(toggle);
        line.Append(capture);
        line.Append(conflict);

        var row = Box.New(Orientation.Vertical, 2);
        row.Append(line);
        row.Append(hint);
        _root.Append(row);

        return new Row(toggle, capture, hint, conflict);
    }

    private bool OnToggle(Position position, bool enabled)
    {
        if (!_painting)
        {
            Apply(_controller.Toggle(position, enabled));
        }

        return false; // let GTK apply the state; Apply already holds the controller's answer
    }

    private bool OnKeyPressed(Position position, uint keyval, uint state)
    {
        if (keyval == ESCAPE_KEYVAL)
        {
            _rows[position].Hint.SetLabel("");
            Apply(_controller.Clear(position));
            return true;
        }

        // Modifiers themselves must not report as a rejected press; the user is still holding them.
        if (AcceleratorFormat.IsModifierKey(keyval))
        {
            return true;
        }

        if (AcceleratorFormat.Format(keyval, state) is not { } accelerator)
        {
            _rows[position].Hint.SetLabel(HINT);
            return true;
        }

        Apply(_controller.Capture(position, accelerator));
        return true;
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
        row.Hint.SetLabel("");
        row.Conflict.SetMarkup(state.ConflictOwner is null ? "" : AMBER_DOT);
        row.Conflict.SetHasTooltip(state.ConflictOwner is not null);
        row.Conflict.SetTooltipText(state.ConflictOwner is { } owner ? $"in use by {owner}" : "");
    }

    private Widget Footer()
    {
        var box = Box.New(Orientation.Horizontal, 6);
        box.Append(Confirmed("Reset to defaults", "Reset all 11 shortcuts to their defaults?",
            "Reset", () =>
            {
                var skipped = _controller.ResetToDefaults();
                _footerStatus.SetLabel(skipped.Count == 0
                    ? ""
                    : $"skipped {string.Join(", ", skipped.Select(c => $"{ConfigDefaults.Token(c.Position)} (in use by {c.Owner})"))}");
                Refresh();
            }));
        box.Append(Confirmed("Remove all Tiler shortcuts", "Remove all 11 Tiler shortcuts? Your bindings are kept.",
            "Remove all", () =>
            {
                var removed = _controller.RemoveAll().Removed.Count;
                _footerStatus.SetLabel(removed == 0 ? "no Tiler shortcuts to remove" : $"removed {removed}");
                Refresh();
            }));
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

        var answers = Box.New(Orientation.Horizontal, 6);
        answers.Append(confirm);
        answers.Append(cancel);

        var body = Box.New(Orientation.Vertical, 6);
        body.SetMarginTop(8);
        body.SetMarginBottom(8);
        body.SetMarginStart(8);
        body.SetMarginEnd(8);
        body.Append(Label.New(question));
        body.Append(answers);
        popover.SetChild(body);

        button.OnClicked += (_, _) => popover.Popup();
        return button;
    }

    private sealed record Row(Switch Toggle, Button Capture, Label Hint, Label Conflict);
}
