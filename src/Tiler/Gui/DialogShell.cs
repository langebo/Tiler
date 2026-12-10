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
    private const string APP_NAME = "Tiler";
    private const string WINDOW_TITLE = "Tiler Settings";
    private const string ABOUT = "About Tiler";
    private const string QUIT = "Quit";
    private const string MAIN_MENU = "Main Menu";

    // A helper flip or a monitor change made elsewhere has to show up on its own while it is open.
    private const uint STATUS_REFRESH_MS = 5_000;

    // The scene the screenshot script asks for: three seconds after the first frame, so the first
    // gather and the rows it paints are both on screen.
    private const uint SCREENSHOT_SETTLE_MS = 3_000;

    private static readonly string[] SECTIONS = ["Status", "Shortcuts", "Helper", "About"];

    // The first frame-clock tick is the "first frame" the < 500 ms target measures.
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    public static int Run(string[] args)
    {
        if (ParseArgs(args) is not { } options)
        {
            // cli.md's bad-usage code: this surface is test-only, so the usage line is its only doc.
            Console.Error.WriteLine("tiler: usage: tiler gui [--cycles N] [--screenshot PATH]");
            return 1;
        }

        var cycles = options.Cycles;
        var captureFailed = false;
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

                // The heading is a label, not the frame's own title: a frame title renders at caption
                // weight, which is what made the four sections read as a scaffold.
                var heading = Label.New(title);
                heading.AddCssClass("title-4");
                heading.SetXalign(0f);

                var card = Box.New(Orientation.Vertical, Layout.ROW_SPACING);
                card.SetMarginTop(Layout.FRAME_PADDING);
                card.SetMarginBottom(Layout.FRAME_PADDING);
                card.SetMarginStart(Layout.FRAME_PADDING);
                card.SetMarginEnd(Layout.FRAME_PADDING);
                card.Append(heading);
                card.Append(content);

                var frame = Frame.New(null);
                frame.SetChild(card);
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
            window.SetTitlebar(Titlebar());
            // The menu's two actions; `win.` is the prefix an ApplicationWindow's action group answers to.
            var about = Gio.SimpleAction.New("about", null);
            about.OnActivate += (_, _) => ShowAbout(window);
            var quit = Gio.SimpleAction.New("quit", null);
            quit.OnActivate += (_, _) => app.Quit();
            window.AddAction(about);
            window.AddAction(quit);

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

            // The screenshot script's settle: the first gather reaches D-Bus after the first frame,
            // so a shot taken at once would show the amber placeholder instead of real verdicts.
            if (options.Screenshot is { } path)
            {
                GLib.Functions.TimeoutAdd(0, SCREENSHOT_SETTLE_MS, () =>
                {
                    captureFailed = !Capture(window, path);
                    app.Quit();
                    return false;
                });
            }
        }

        app.OnActivate += (_, _) => OpenWindow();
        // Gio parses the command line itself; --cycles and --screenshot are ours, so give it nothing.
        var result = app.Run([]);
        return captureFailed ? 1 : result;
    }

    /// <summary>
    /// The window as GTK itself renders it — client-side decorations included — so the screenshot
    /// script needs no D-Bus: GNOME Shell 51 denies `org.gnome.Shell.Screenshot` to ordinary clients.
    /// </summary>
    private static bool Capture(ApplicationWindow window, string path)
    {
        var width = window.GetWidth();
        var height = window.GetHeight();
        if (width <= 0 || height <= 0)
        {
            Console.Error.WriteLine($"tiler: screenshot: the window has no size ({width}×{height})");
            return false;
        }

        var snapshot = Gtk.Snapshot.New();
        Gtk.WidgetPaintable.New(window).Snapshot(snapshot, width, height);
        if (((Gtk.Native)window).GetRenderer() is not { } renderer)
        {
            Console.Error.WriteLine("tiler: screenshot: the window has no renderer");
            return false;
        }

        var viewport = Graphene.Rect.Alloc();
        viewport.Init(0, 0, width, height);
        if (snapshot.FreeToNode() is not { } node)
        {
            Console.Error.WriteLine("tiler: screenshot: the window rendered nothing");
            return false;
        }

        var texture = renderer.RenderTexture(node, viewport);
        if (!texture.SaveToPng(path))
        {
            Console.Error.WriteLine($"tiler: screenshot: could not write {path}");
            return false;
        }

        Console.WriteLine($"screenshot {path} {width}x{height}");
        return true;
    }

    // Test-only surface for the 50× open/close run and the screenshot script; deliberately absent
    // from cli.md. A malformed one is a usage error rather than a silently ignored argument.
    private static (int? Cycles, string? Screenshot)? ParseArgs(string[] args)
    {
        int? cycles = null;
        string? screenshot = null;
        for (var index = 0; index + 1 < args.Length; index += 2)
        {
            switch (args[index])
            {
                case "--cycles" when int.TryParse(args[index + 1], out var count) && count > 0:
                    cycles = count;
                    break;
                case "--screenshot" when args[index + 1].Length > 0:
                    screenshot = args[index + 1];
                    break;
                default:
                    return null;
            }
        }

        return args.Length % 2 == 0 ? (cycles, screenshot) : null;
    }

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
    /// The chrome around the sections: a menu button carrying the window's About and Quit actions, so
    /// the dialog is an app window rather than a bare surface.
    /// </summary>
    private static HeaderBar Titlebar()
    {
        var menu = Gio.Menu.New();
        menu.Append(ABOUT, "win.about");
        menu.Append(QUIT, "win.quit");

        var button = MenuButton.New();
        button.SetIconName("open-menu-symbolic");
        button.SetTooltipText(MAIN_MENU);
        button.SetMenuModel(menu);

        var header = HeaderBar.New();
        header.PackEnd(button);
        return header;
    }

    /// <summary>
    /// The same version, icon and link the About section shows — the section keeps the doctor output
    /// button, which is functional content rather than chrome, so both stay.
    /// </summary>
    private static void ShowAbout(ApplicationWindow window)
    {
        var about = AboutDialog.New();
        about.SetProgramName(APP_NAME);
        about.SetLogoIconName(APPLICATION_ID);
        about.SetVersion(AboutSection.Version);
        about.SetWebsite(AboutSection.WEBSITE_URL);
        about.SetModal(true);
        about.SetTransientFor(window);
        about.Present();
    }

    /// <summary>
    /// The Status frame's four rows: a pictogram, a severity mark and a detail line each, built once
    /// and updated in place, so a re-gather rewrites text and colour and never the widget tree.
    /// </summary>
    private sealed class StatusSection
    {
        private static readonly Subsystem[] SUBSYSTEMS = Enum.GetValues<Subsystem>();

        private readonly (TileIcons.SeverityDot Dot, Label Detail)[] _rows;

        public StatusSection()
        {
            Root.SetColumnSpacing(Layout.COLUMN_SPACING);
            Root.SetRowSpacing(Layout.ROW_SPACING);
            _rows = SUBSYSTEMS.Select((subsystem, index) => Add(subsystem, StatusModel.Placeholder[index], index))
                .ToArray();
            Render(StatusModel.Placeholder);
        }

        public Grid Root { get; } = Grid.New();

        public void Render(IReadOnlyList<StatusRow> rows)
        {
            for (var index = 0; index < _rows.Length; index++)
            {
                var (dot, detail) = _rows[index];
                dot.SetSeverity(rows[index].Severity);
                detail.SetText(rows[index].Detail);
                detail.SetTooltipText(rows[index].Tooltip);
            }
        }

        private (TileIcons.SeverityDot Dot, Label Detail) Add(Subsystem subsystem, StatusRow row, int index)
        {
            var dot = new TileIcons.SeverityDot(row.Severity);
            var detail = Label.New(row.Detail);
            detail.SetXalign(0f);
            detail.SetHexpand(true);
            detail.SetWrap(true);
            // Three columns, so every mark sits above the next and every line of text starts at the same x.
            Root.Attach(TileIcons.SubsystemIcon(subsystem, Align.Start), 0, index, 1, 1);
            Root.Attach(dot.Widget, 1, index, 1, 1);
            Root.Attach(detail, 2, index, 1, 1);
            return (dot, detail);
        }
    }
}
