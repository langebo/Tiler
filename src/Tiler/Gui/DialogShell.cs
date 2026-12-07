using System.Diagnostics;
using Gtk;
using Tiler.Config;

namespace Tiler.Gui;

/// <summary>
/// `tiler gui`: the 400×520 settings window with its section containers
/// (docs/features/settings-dialog.md); the Helper frame exists on Wayland only. GTK4 references live
/// only in `Gui/`, so the bindings surface stays auditable; the caller confirms <see cref="GtkProbe"/> first.
/// </summary>
internal static class DialogShell
{
    private const string APPLICATION_ID = "dev.blange.tiler";
    private const string WINDOW_TITLE = "Tiler Settings";

    // A helper flip or a monitor change made elsewhere has to show up on its own while it is open.
    private const uint STATUS_REFRESH_MS = 5_000;

    private static readonly string[] SECTIONS = ["Status", "Shortcuts", "Helper", "About"];

    // The first frame-clock tick is the "first frame" the < 500 ms target measures.
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    public static int Run(string[] args)
    {
        var cycles = ParseCycles(args);
        // Same dependency construction as `doctor --install-keybindings`: the config layer degrades
        // to built-in defaults without a schema, and this process is the only writer.
        var config = new GSettingsConfig(Console.Error);
        var store = GirCoreKeybindingStore.Open();
        var shortcuts = new ShortcutsController(config, store,
            new KeybindingManager(store, InstallChannels.Detect().Channel));

        // The Helper frame runs `install-helper`'s own seams; only this process's config and bus are
        // filled in. The shell store opens on first install, so an X11 run never touches it.
        var shell = new Lazy<IGSettings>(() => GirCoreGSettings.Open(HelperInstall.SHELL_SCHEMA_ID));
        HelperInstallSeams HelperSeams() => new()
        {
            SessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
            DataHome = Doctor.DataHome(),
            Config = new(() => config),
            Shell = shell,
            BusAddress = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"),
        };

        var app = Application.New(APPLICATION_ID, Gio.ApplicationFlags.FlagsNone);
        var opened = 0;

        void OpenWindow()
        {
            var index = ++opened;
            var status = new StatusSection();
            var shortcutsFrame = new ShortcutsSection(shortcuts, config);
            var helper = HelperController.Visible(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"))
                ? new HelperSection(new HelperController(config, HelperSeams), config)
                : null;

            var sections = Box.New(Orientation.Vertical, Layout.SECTION_SPACING);
            sections.SetMarginTop(Layout.PAGE_MARGIN);
            sections.SetMarginBottom(Layout.PAGE_MARGIN);
            sections.SetMarginStart(Layout.PAGE_MARGIN);
            sections.SetMarginEnd(Layout.PAGE_MARGIN);
            foreach (var title in SECTIONS)
            {
                Widget? content = title switch
                {
                    "Status" => status.Root,
                    "Shortcuts" => shortcutsFrame.Root,
                    // No frame at all off Wayland: the helper is not a problem there.
                    "Helper" => helper?.Root,
                    _ => new AboutSection().Root,
                };
                if (content is null)
                {
                    continue;
                }

                content.SetMarginTop(Layout.FRAME_PADDING);
                content.SetMarginBottom(Layout.FRAME_PADDING);
                content.SetMarginStart(Layout.FRAME_PADDING);
                content.SetMarginEnd(Layout.FRAME_PADDING);

                var frame = Frame.New(title);
                frame.SetChild(content);
                sections.Append(frame);
            }

            // The sections scroll instead of pushing the window: a natural height taller than the
            // nominal one used to grow the window past the bottom of the display.
            var scroller = ScrolledWindow.New();
            scroller.SetPolicy(PolicyType.Never, PolicyType.Automatic);
            scroller.SetPropagateNaturalHeight(false);
            scroller.SetChild(sections);

            var window = ApplicationWindow.New(app);
            window.SetTitle(WINDOW_TITLE);
            // Same name the desktop entry and the hicolor icon use, so the shell matches them.
            window.SetIconName(APPLICATION_ID);
            window.SetDefaultSize(Layout.WINDOW_WIDTH, WindowHeight());
            window.SetChild(scroller);

            var gathering = false;
            void RefreshStatus()
            {
                // A gather slower than the tick must not queue another one behind it.
                if (gathering)
                {
                    return;
                }

                gathering = true;
                _ = Task.Run(async () =>
                {
                    IReadOnlyList<DoctorRow>? rows = null;
                    try
                    {
                        rows = await Doctor.GatherAsync().ConfigureAwait(false);
                    }
                    finally
                    {
                        GLib.Functions.IdleAdd(0, () =>
                        {
                            // A gather that throws leaves the rows the window already shows.
                            if (rows is not null)
                            {
                                status.Render(StatusModel.Compose(rows));
                                helper?.Render(rows);
                            }

                            gathering = false;
                            return false;
                        });
                    }
                });
            }

            // The gather reaches D-Bus, so it starts after the first frame is on screen; the timer
            // keeps it current and is dropped with the window.
            RefreshStatus();
            var timer = GLib.Functions.TimeoutAdd(0, STATUS_REFRESH_MS, () =>
            {
                RefreshStatus();
                return true;
            });
            window.OnDestroy += (_, _) =>
            {
                GLib.Functions.SourceRemove(timer);
                // The config subscriptions are the window's only lifeline out of the process-wide
                // settings store; without this every closed window and its widget tree outlive it.
                shortcutsFrame.Detach();
                helper?.Detach();
            };

            window.AddTickCallback((_, _) =>
            {
                var firstFrameMs = Clock.Elapsed.TotalMilliseconds;
                GLib.Functions.IdleAdd(0, () =>
                {
                    if (index == 1)
                    {
                        Console.WriteLine($"first-frame-ms {firstFrameMs:F1}");
                    }

                    // No --cycles: the window stays until the user closes it, and the
                    // GtkApplication quits with its last window.
                    if (cycles is not { } total)
                    {
                        return false;
                    }

                    // Open the next window before destroying this one: a GtkApplication quits as
                    // soon as its last window goes away.
                    if (index < total)
                    {
                        OpenWindow();
                    }

                    window.Destroy();
                    if (index >= total)
                    {
                        app.Quit();
                    }

                    return false;
                });
                return false;
            });

            window.Present();
        }

        app.OnActivate += (_, _) => OpenWindow();
        // Gio parses the command line itself; --cycles is ours, so give it nothing to parse.
        return app.Run([]);
    }

    // Test-only surface for the 50× open/close run; deliberately absent from cli.md.
    private static int? ParseCycles(string[] args) =>
        args is ["--cycles", var value] && int.TryParse(value, out var count) && count > 0 ? count : null;

    /// <summary>
    /// The nominal height, clamped to the first monitor. GDK4 exposes no work area, so that monitor's
    /// geometry minus the title bar and panel allowance stands in for one.
    /// </summary>
    private static int WindowHeight()
    {
        if (Gdk.Display.GetDefault()?.GetMonitors() is not { } monitors || monitors.GetNItems() == 0
            || monitors.GetObject(0) is not Gdk.Monitor monitor)
        {
            return Layout.WINDOW_HEIGHT;
        }

        monitor.GetGeometry(out var geometry);
        return Math.Max(Layout.MIN_WINDOW_HEIGHT,
            Math.Min(Layout.WINDOW_HEIGHT, geometry.Height - Layout.DISPLAY_MARGIN));
    }

    /// <summary>
    /// The Status frame's four rows: a dot and a detail line each, built once and updated in place,
    /// so a re-gather rewrites text and never the widget tree.
    /// </summary>
    private sealed class StatusSection
    {
        private const string DOT = "●";

        private readonly (Label Dot, Label Detail)[] _rows;

        public StatusSection()
        {
            Root.SetColumnSpacing(Layout.COLUMN_SPACING);
            Root.SetRowSpacing(Layout.ROW_SPACING);
            _rows = StatusModel.Placeholder.Select((row, index) => Add(row, index)).ToArray();
            Render(StatusModel.Placeholder);
        }

        public Grid Root { get; } = Grid.New();

        public void Render(IReadOnlyList<StatusRow> rows)
        {
            for (var index = 0; index < _rows.Length; index++)
            {
                var (dot, detail) = _rows[index];
                dot.SetMarkup($"<span foreground=\"{Palette(rows[index].Severity)}\">{DOT}</span>");
                detail.SetText(rows[index].Detail);
                detail.SetTooltipText(rows[index].Tooltip);
            }
        }

        private (Label Dot, Label Detail) Add(StatusRow row, int index)
        {
            var dot = Label.New(DOT);
            dot.SetValign(Align.Start);
            var detail = Label.New(row.Detail);
            detail.SetXalign(0f);
            detail.SetHexpand(true);
            detail.SetWrap(true);
            // Two columns, so every dot sits above the next and every line of text starts at the same x.
            Root.Attach(dot, 0, index, 1, 1);
            Root.Attach(detail, 1, index, 1, 1);
            return (dot, detail);
        }

        // The GNOME palette, so a dot reads the same green/amber/red the shell uses for its own state.
        private static string Palette(DoctorSeverity severity) => severity switch
        {
            DoctorSeverity.Green => "#33d17a",
            DoctorSeverity.Amber => "#f8e45c",
            _ => "#e01b24",
        };
    }
}
