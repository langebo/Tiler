using System.Diagnostics;
using Gtk;

namespace Tiler.Gui;

/// <summary>
/// `tiler gui`: the empty 400×520 settings window with its four section containers
/// (docs/features/settings-dialog.md). The only module that references GTK4, so the bindings surface
/// stays auditable; the caller confirms <see cref="GtkProbe"/> first.
/// </summary>
internal static class DialogShell
{
    private const string APPLICATION_ID = "dev.blange.tiler";
    private const string WINDOW_TITLE = "Tiler Settings";

    private static readonly string[] SECTIONS = ["Status", "Shortcuts", "Helper", "About"];

    // The first frame-clock tick is the "first frame" the < 500 ms target measures.
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    public static int Run(string[] args)
    {
        var cycles = ParseCycles(args);
        var app = Application.New(APPLICATION_ID, Gio.ApplicationFlags.FlagsNone);
        var opened = 0;

        void OpenWindow()
        {
            var index = ++opened;

            var sections = Box.New(Orientation.Vertical, 12);
            sections.SetMarginTop(12);
            sections.SetMarginStart(12);
            sections.SetMarginEnd(12);
            foreach (var title in SECTIONS)
            {
                var frame = Frame.New(title);
                frame.SetChild(Label.New("no content yet"));
                sections.Append(frame);
            }

            var window = ApplicationWindow.New(app);
            window.SetTitle(WINDOW_TITLE);
            window.SetDefaultSize(400, 520);
            window.SetChild(sections);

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
}
