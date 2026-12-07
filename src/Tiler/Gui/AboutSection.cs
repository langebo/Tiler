using Gtk;

namespace Tiler.Gui;

/// <summary>
/// The About frame (docs/features/settings-dialog.md § Dialog scope 4): version, the two links and
/// the *Copy doctor output* button. The clipboard text comes from <see cref="Doctor.RenderReport"/>, so
/// it is the same bytes `tiler doctor` prints; the gather runs on click so the first frame is not
/// delayed.
/// </summary>
internal sealed class AboutSection
{
    private const string WEBSITE_URL = "https://blange.dev";
    private const string COPY_DOCTOR = "Copy doctor output";
    private const string COPIED = "copied";

    private readonly Button _copy = Button.NewWithLabel(COPY_DOCTOR);

    public AboutSection()
    {
        // 4-part assembly version would print `0.1.0.0`; three parts is what `tiler --version` shows.
        var version = Label.New($"Tiler {typeof(AboutSection).Assembly.GetName().Version?.ToString(3) ?? "0.1.0"}");
        version.SetXalign(0f);

        var repo = LinkButton.New(HelperController.REPO_URL);
        repo.SetHalign(Align.Start);
        var website = LinkButton.New(WEBSITE_URL);
        website.SetHalign(Align.Start);

        _copy.SetHalign(Align.Start);
        _copy.OnClicked += (_, _) => CopyDoctorOutput();

        Root.Append(version);
        Root.Append(repo);
        Root.Append(website);
        Root.Append(_copy);
    }

    public Box Root { get; } = Box.New(Orientation.Vertical, Layout.ROW_SPACING);

    private void CopyDoctorOutput()
    {
        _copy.SetSensitive(false);
        _ = Task.Run(async () =>
        {
            string? text = null;
            try
            {
                text = Doctor.RenderReport(await Doctor.GatherAsync().ConfigureAwait(false));
            }
            finally
            {
                // GTK is not thread-safe: the clipboard write hops back to the main loop.
                GLib.Functions.IdleAdd(0, () =>
                {
                    if (text is not null)
                    {
                        Gdk.Display.GetDefault()?.GetClipboard().SetText(text);
                        _copy.SetLabel(COPIED);
                    }

                    _copy.SetSensitive(true);
                    return false;
                });
            }
        });
    }
}
