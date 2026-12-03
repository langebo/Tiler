namespace Tiler.Gui;

/// <summary>One line of the Status section: the subsystem row it belongs to, its verdict, and what it says.</summary>
internal sealed record StatusRow(string Label, DoctorSeverity Severity, string Detail, string? Tooltip);

/// <summary>
/// The Status section's rendering decision, deliberately GTK-free so it can be table-tested from
/// fixture `doctor` rows: four rows in fixed order, each carrying the worst verdict of its subsystem
/// and that row's remediation as the tooltip. The content is doctor's, so `tiler gui` and
/// `tiler doctor` cannot disagree about what is broken.
/// </summary>
internal static class StatusModel
{
    private const string REGISTERED = ": registered ";

    /// <summary>
    /// The four lines before the first gather lands: amber, because nothing is known yet. Same order
    /// as <see cref="Compose"/>, which is what lets the shell update the labels it built from this.
    /// </summary>
    public static IReadOnlyList<StatusRow> Placeholder { get; } =
        Enum.GetValues<Subsystem>().Select(Empty).ToArray();

    public static IReadOnlyList<StatusRow> Compose(IReadOnlyList<DoctorRow> doctorRows) =>
        Enum.GetValues<Subsystem>().Select(subsystem => Row(doctorRows, subsystem)).ToArray();

    private static StatusRow Empty(Subsystem subsystem) =>
        new(subsystem.ToString(), DoctorSeverity.Amber, "…", null);

    private static StatusRow Row(IReadOnlyList<DoctorRow> doctorRows, Subsystem subsystem)
    {
        var rows = doctorRows.Where(row => row.Subsystem == subsystem).ToArray();
        if (rows.Length == 0)
        {
            // Only a non-Wayland session has no helper rows, and there the helper is not a problem.
            return new StatusRow(subsystem.ToString(), DoctorSeverity.Green,
                "not applicable (non-Wayland session)", null);
        }

        // `MaxBy` keeps the first of equal severities, i.e. the row that speaks for the subsystem.
        var worst = rows.MaxBy(row => row.Severity)!;
        return new StatusRow(subsystem.ToString(), worst.Severity,
            worst.Severity is DoctorSeverity.Green ? Summary(subsystem, rows, worst) : worst.Text,
            worst.Remediation);
    }

    /// <summary>A green row sums its whole subsystem up instead of naming the one line it came from.</summary>
    private static string Summary(Subsystem subsystem, DoctorRow[] rows, DoctorRow first) => subsystem switch
    {
        Subsystem.Backend => $"{first.Text}, {MonitorCount(rows)}",
        Subsystem.Config => $"{ChannelText(rows, first)}, {Shortcuts(rows)}",
        _ => first.Text,
    };

    private static string MonitorCount(DoctorRow[] rows)
    {
        var monitors = rows.Count(row => row.Text.StartsWith(Doctor.MONITOR_ROW, StringComparison.Ordinal));
        return monitors == 1 ? "1 monitor" : $"{monitors} monitors";
    }

    private static string ChannelText(DoctorRow[] rows, DoctorRow first) =>
        rows.FirstOrDefault(row => row.Text.StartsWith(Doctor.CHANNEL_ROW, StringComparison.Ordinal))?.Text
        ?? first.Text;

    private static string Shortcuts(DoctorRow[] rows)
    {
        var bindings = rows
            .Where(row => row.Text.StartsWith(Doctor.KEYBINDING_ROW, StringComparison.Ordinal))
            .ToArray();
        var registered = bindings.Count(row => row.Text.Contains(REGISTERED, StringComparison.Ordinal));
        return $"{registered}/{bindings.Length} shortcuts registered";
    }
}
